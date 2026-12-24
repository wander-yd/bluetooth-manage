package app.earswitch;

import android.bluetooth.*;
import android.content.Context;
import android.os.SystemClock;
import java.lang.reflect.InvocationTargetException;
import java.util.*;

/** Connects and disconnects headphones on this phone. connect and disconnect wait for the result, so not on the main thread. */
final class Headphones implements Protocol.Control {
    private static final int LIMIT = 15000, STEP = 250;

    private final Context context;
    private final BluetoothAdapter adapter;
    private volatile BluetoothProfile music, calls;

    Headphones(Context context, BluetoothAdapter adapter) { this.context = context; this.adapter = adapter; }

    void open() {
        if (!adapter.isEnabled()) return;
        BluetoothProfile.ServiceListener listener = new BluetoothProfile.ServiceListener() {
            public void onServiceConnected(int profile, BluetoothProfile proxy) {
                if (profile == BluetoothProfile.A2DP) music = proxy; else calls = proxy;
            }
            public void onServiceDisconnected(int profile) {
                if (profile == BluetoothProfile.A2DP) music = null; else calls = null;
            }
        };
        if (music == null) adapter.getProfileProxy(context, listener, BluetoothProfile.A2DP);
        if (calls == null) adapter.getProfileProxy(context, listener, BluetoothProfile.HEADSET);
    }

    void close() {
        try {
            if (music != null) adapter.closeProfileProxy(BluetoothProfile.A2DP, music);
            if (calls != null) adapter.closeProfileProxy(BluetoothProfile.HEADSET, calls);
        } catch (RuntimeException ignored) { }
        music = calls = null;
    }

    List<BluetoothDevice> paired() {
        List<BluetoothDevice> all = new ArrayList<>();
        Set<BluetoothDevice> bonded = adapter.getBondedDevices();
        if (bonded != null) for (BluetoothDevice device : bonded) {
            BluetoothClass kind = device.getBluetoothClass();
            if (kind == null || kind.getMajorDeviceClass() == BluetoothClass.Device.Major.AUDIO_VIDEO
                    || kind.getMajorDeviceClass() == BluetoothClass.Device.Major.UNCATEGORIZED) all.add(device);
        }
        return all;
    }

    @Override public Map<String, Boolean> list() {
        Map<String, Boolean> all = new LinkedHashMap<>();
        for (BluetoothDevice device : paired()) all.put(device.getAddress(), connected(device));
        return all;
    }

    @Override public String connect(String mac) { return change(mac, true); }
    @Override public String disconnect(String mac) { return change(mac, false); }

    boolean connected(BluetoothDevice device) { return state(music, device) == BluetoothProfile.STATE_CONNECTED; }

    private String change(String mac, boolean on) {
        BluetoothDevice device = null;
        for (BluetoothDevice d : paired()) if (d.getAddress().equals(mac)) device = d;
        if (device == null) return "手機沒有配對這副耳機";
        long start = SystemClock.elapsedRealtime();
        while (music == null) {
            if (SystemClock.elapsedRealtime() - start > 3000) return "手機藍牙還沒準備好";
            SystemClock.sleep(STEP);
        }
        start = SystemClock.elapsedRealtime();
        long asked = 0;
        while (!reached(device, on)) {
            long now = SystemClock.elapsedRealtime();
            if (now - start > LIMIT) return on ? "手機連不上耳機，請確認耳機已開機、在附近" : "手機無法斷開耳機";
            // Headphones that just left the laptop may refuse for a moment, so ask again while nothing is happening.
            if (asked == 0 || (now - asked > 5000 && state(music, device) != BluetoothProfile.STATE_CONNECTING
                    && state(music, device) != BluetoothProfile.STATE_DISCONNECTING)) {
                asked = now;
                call(music, "music", device, on);
                call(calls, "calls", device, on);
            }
            SystemClock.sleep(STEP);
        }
        return null;
    }

    private boolean reached(BluetoothDevice device, boolean on) {
        int m = state(music, device), c = state(calls, device);
        return on ? m == BluetoothProfile.STATE_CONNECTED
                  : m == BluetoothProfile.STATE_DISCONNECTED && (c == BluetoothProfile.STATE_DISCONNECTED || c < 0);
    }

    /** Android has no public call for this; the method exists but is hidden, so it is reached by name. */
    private static void call(BluetoothProfile profile, String label, BluetoothDevice device, boolean on) {
        String what = (on ? "connect " : "disconnect ") + label + ": ";
        if (profile == null) { Log.add(what + "not ready"); return; }
        try {
            Log.add(what + profile.getClass().getMethod(on ? "connect" : "disconnect", BluetoothDevice.class).invoke(profile, device));
        } catch (InvocationTargetException e) {
            Log.add(what + e.getCause());
        } catch (Exception e) {
            Log.add(what + e);
        }
    }

    private static int state(BluetoothProfile profile, BluetoothDevice device) {
        try { return profile == null ? -1 : profile.getConnectionState(device); }
        catch (RuntimeException e) { return -1; }
    }
}
