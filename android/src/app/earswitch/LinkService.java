package app.earswitch;

import android.app.*;
import android.bluetooth.*;
import android.content.*;
import android.content.pm.PackageManager;
import android.os.*;
import java.util.concurrent.atomic.AtomicBoolean;

/** Stays running so that the laptop can reach the phone while the app is closed. */
public class LinkService extends Service {
    static final String CONNECT = "android.permission.BLUETOOTH_CONNECT";

    final class Here extends Binder { LinkService service() { return LinkService.this; } }

    interface Job { String run(); }
    interface Done { void done(String problem); }

    private final Handler main = new Handler(Looper.getMainLooper());
    private final AtomicBoolean busy = new AtomicBoolean();
    BluetoothAdapter adapter;
    Headphones headphones;
    LaptopLink link;
    Switcher switcher;
    private BroadcastReceiver receiver;

    static boolean allowed(Context c) {
        return Build.VERSION.SDK_INT < 31 || c.checkSelfPermission(CONNECT) == PackageManager.PERMISSION_GRANTED;
    }

    static void start(Context c) {
        // startForegroundService is newer than the android-23 jar this is built with.
        try { Context.class.getMethod("startForegroundService", Intent.class).invoke(c, new Intent(c, LinkService.class)); }
        catch (Exception e) { Log.add("start: " + (e.getCause() == null ? e : e.getCause())); }
    }

    @Override public void onCreate() {
        super.onCreate();
        startForeground(1, notification());
        BluetoothManager manager = (BluetoothManager) getSystemService(BLUETOOTH_SERVICE);
        adapter = manager == null ? null : manager.getAdapter();
        if (adapter == null || !allowed(this)) { stopSelf(); return; }
        Log.add(Build.MANUFACTURER + " " + Build.MODEL + " Android " + Build.VERSION.RELEASE);
        headphones = new Headphones(this, adapter);
        link = new LaptopLink(adapter, getSharedPreferences("link", MODE_PRIVATE));
        switcher = new Switcher(headphones, link);
        headphones.open();
        link.serve(new LaptopLink.Server() { public String answer(String line) {
            if (!line.startsWith("CONNECT ") && !line.startsWith("DISCONNECT ")) return Protocol.answer(line, headphones);
            // Never wait here: the phone may itself be waiting for an answer from the laptop.
            if (!busy.compareAndSet(false, true)) return "ERR 手機正在處理上一個動作";
            try { return Protocol.answer(line, headphones); }
            catch (RuntimeException e) { Log.add("" + e); return "ERR 手機出現問題"; }
            finally { busy.set(false); }
        }});
        receiver = new BroadcastReceiver() { @Override public void onReceive(Context c, Intent i) {
            int state = i.getIntExtra(BluetoothAdapter.EXTRA_STATE, 0);
            if (state == BluetoothAdapter.STATE_ON) headphones.open();
            if (state == BluetoothAdapter.STATE_OFF) headphones.close();
            link.bluetoothChanged();
        }};
        registerReceiver(receiver, new IntentFilter(BluetoothAdapter.ACTION_STATE_CHANGED));
    }

    boolean ready() { return switcher != null; }

    /** Runs one job off the main thread and reports back on it. */
    void run(final Job job, final Done done) {
        if (!busy.compareAndSet(false, true)) { done.done("上一個動作還沒完成，請稍等"); return; }
        new Thread("job") { @Override public void run() {
            String problem;
            try { problem = job.run(); }
            catch (RuntimeException e) { Log.add("" + e); problem = "出現問題：" + e; }
            finally { busy.set(false); }
            final String result = problem;
            main.post(new Runnable() { public void run() { done.done(result); }});
        }}.start();
    }

    @Override public int onStartCommand(Intent intent, int flags, int id) {
        if (intent != null && "stop".equals(intent.getAction())) {
            stopForeground(true);
            stopSelf();
            return START_NOT_STICKY;
        }
        startForeground(1, notification());
        return START_STICKY;
    }

    private Notification notification() {
        PendingIntent open = PendingIntent.getActivity(this, 0, new Intent(this, Main.class), PendingIntent.FLAG_IMMUTABLE);
        PendingIntent stop = PendingIntent.getService(this, 1, new Intent(this, LinkService.class).setAction("stop"), PendingIntent.FLAG_IMMUTABLE);
        Notification.Builder builder = new Notification.Builder(this)
                .setSmallIcon(getResources().getIdentifier("status", "drawable", getPackageName()))
                .setContentTitle("耳機切換").setContentText("電腦可以控制這部手機的耳機")
                .setContentIntent(open).setOngoing(true)
                .addAction(new Notification.Action.Builder(null, "停止", stop).build());
        // Channels are newer than the android-23 jar this is built with.
        try {
            Class<?> type = Class.forName("android.app.NotificationChannel");
            Object channel = type.getConstructor(String.class, CharSequence.class, int.class).newInstance("link", "與電腦連動", 2);
            NotificationManager.class.getMethod("createNotificationChannel", type).invoke(getSystemService(NOTIFICATION_SERVICE), channel);
            Notification.Builder.class.getMethod("setChannelId", String.class).invoke(builder, "link");
        } catch (Exception e) { Log.add("channel: " + e); }
        return builder.build();
    }

    @Override public IBinder onBind(Intent intent) { return new Here(); }

    @Override public void onDestroy() {
        if (receiver != null) unregisterReceiver(receiver);
        if (link != null) link.close();
        if (headphones != null) headphones.close();
        super.onDestroy();
    }
}
