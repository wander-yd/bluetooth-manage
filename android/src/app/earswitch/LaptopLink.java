package app.earswitch;

import android.bluetooth.*;
import android.content.SharedPreferences;
import android.os.*;
import java.io.IOException;
import java.util.*;

/** Calls the laptop program, and answers when it calls. */
final class LaptopLink implements Switcher.Link {
    interface Server { String answer(String line); }

    private static final int ANSWER_LIMIT = 45000;

    private final BluetoothAdapter adapter;
    private final SharedPreferences saved;
    private final Handler timer = new Handler(Looper.getMainLooper());
    private final Object change = new Object();
    private volatile BluetoothServerSocket listener;
    private volatile boolean closed;

    LaptopLink(BluetoothAdapter adapter, SharedPreferences saved) { this.adapter = adapter; this.saved = saved; }

    List<BluetoothDevice> laptops() {
        List<BluetoothDevice> all = new ArrayList<>();
        Set<BluetoothDevice> bonded = adapter.getBondedDevices();
        if (bonded != null) for (BluetoothDevice device : bonded) {
            BluetoothClass kind = device.getBluetoothClass();
            if ((kind != null && kind.getMajorDeviceClass() == BluetoothClass.Device.Major.COMPUTER)
                    || device.getAddress().equals(saved.getString("laptop", null))) all.add(device);
        }
        return all;
    }

    /** The chosen laptop, or else the first paired computer. */
    BluetoothDevice laptop() {
        List<BluetoothDevice> all = laptops();
        for (BluetoothDevice device : all) if (device.getAddress().equals(saved.getString("laptop", null))) return device;
        return all.isEmpty() ? null : all.get(0);
    }

    void choose(BluetoothDevice device) { saved.edit().putString("laptop", device.getAddress()).apply(); }

    @Override public String request(String line) throws IOException {
        BluetoothDevice laptop = laptop();
        if (laptop == null) throw new IOException("no laptop paired");
        BluetoothSocket socket = null;
        Runnable giveUp = null;
        try {
            socket = laptop.createRfcommSocketToServiceRecord(Protocol.LAPTOP);
            giveUp = closeLater(socket);
            socket.connect();
            Protocol.writeLine(socket.getOutputStream(), line);
            String answer = Protocol.readLine(socket.getInputStream());
            Log.add("laptop " + line + " -> " + answer);
            return answer;
        } catch (IOException e) {
            Log.add("laptop " + line + ": " + e);
            throw e;
        } finally {
            if (giveUp != null) timer.removeCallbacks(giveUp);
            close(socket);
        }
    }

    /** Bluetooth sockets have no read timeout, so a silent one is closed instead. */
    private Runnable closeLater(final BluetoothSocket socket) {
        Runnable close = new Runnable() { public void run() { close(socket); }};
        timer.postDelayed(close, ANSWER_LIMIT);
        return close;
    }

    private static void close(java.io.Closeable c) {
        try { if (c != null) c.close(); } catch (IOException ignored) { }
    }

    void serve(final Server server) {
        new Thread("laptop-server") { @Override public void run() {
            while (!closed) {
                try {
                    if (!adapter.isEnabled()) { pause(0); continue; }
                    listener = adapter.listenUsingRfcommWithServiceRecord("EarSwitch", Protocol.PHONE);
                    if (closed) break;
                    Log.add("listening");
                    while (true) {
                        final BluetoothSocket client = listener.accept();
                        new Thread("laptop-call") { @Override public void run() { handle(client, server); }}.start();
                    }
                } catch (IOException | RuntimeException e) {
                    if (!closed) Log.add("listener: " + e);
                }
                close(listener);
                if (!closed) pause(5000);
            }
            close(listener);
        }}.start();
    }

    private void handle(BluetoothSocket client, Server server) {
        Runnable giveUp = closeLater(client);
        try {
            String line = Protocol.readLine(client.getInputStream());
            choose(client.getRemoteDevice());
            String answer = server.answer(line);
            Log.add("asked " + line + " -> " + answer);
            Protocol.writeLine(client.getOutputStream(), answer);
            // Let the laptop close first, so the answer isn't cut off.
            client.getInputStream().read();
        } catch (IOException e) {
            Log.add("call: " + e);
        } finally {
            timer.removeCallbacks(giveUp);
            close(client);
        }
    }

    /** Waits until Bluetooth changes, or the time is up. 0 waits only for the change. */
    private void pause(long milliseconds) {
        synchronized (change) {
            if (closed || (milliseconds == 0 && adapter.isEnabled())) return;
            try { change.wait(milliseconds); } catch (InterruptedException ignored) { }
        }
    }

    void bluetoothChanged() { synchronized (change) { change.notifyAll(); } }

    void close() {
        closed = true;
        close(listener);
        bluetoothChanged();
    }
}
