package app.earswitch;

import android.app.*;
import android.bluetooth.BluetoothDevice;
import android.content.*;
import android.graphics.Color;
import android.graphics.drawable.GradientDrawable;
import android.os.*;
import android.view.*;
import android.widget.*;
import java.io.IOException;
import java.util.*;

public class Main extends Activity {
    static final int REFRESH = 1500, ASK_LAPTOP = 10000;

    final Handler main = new Handler(Looper.getMainLooper());
    final Map<BluetoothDevice, TextView> states = new LinkedHashMap<>();
    /** What the laptop last said; null when it can't be reached. */
    Map<String, Boolean> laptopStates;
    boolean laptopAsked, asking, asked, working, bound;
    long lastAsk;
    LinkService service;
    LinearLayout list;
    TextView result;
    Button laptopButton;

    final ServiceConnection connection = new ServiceConnection() {
        public void onServiceConnected(ComponentName name, IBinder binder) {
            service = ((LinkService.Here) binder).service();
            fill();
        }
        public void onServiceDisconnected(ComponentName name) { service = null; }
    };

    final Runnable refresh = new Runnable() { public void run() {
        show();
        if (!working && SystemClock.elapsedRealtime() - lastAsk > ASK_LAPTOP) askLaptop();
        main.postDelayed(this, REFRESH);
    }};

    @Override protected void onCreate(Bundle saved) {
        super.onCreate(saved);
        LinearLayout page = column();
        page.setPadding(dp(20), dp(24), dp(20), dp(32));
        page.addView(text("耳機切換", 24, Color.WHITE));
        result = text("", 16, 0xFFD5D0E4);
        page.addView(result);
        list = column();
        page.addView(list);
        page.addView(button("複製記錄", new Runnable() { public void run() {
            ((ClipboardManager) getSystemService(CLIPBOARD_SERVICE)).setPrimaryClip(ClipData.newPlainText("log", Log.all()));
            Toast.makeText(Main.this, "已複製", Toast.LENGTH_SHORT).show();
        }}));
        ScrollView scroll = new ScrollView(this);
        scroll.setBackgroundColor(0xFF1D1A2B);
        scroll.setFitsSystemWindows(true);
        scroll.addView(page);
        setContentView(scroll);
    }

    @Override protected void onStart() {
        super.onStart();
        if (LinkService.allowed(this)) open();
        else if (!asked) {
            asked = true;
            requestPermissions(Build.VERSION.SDK_INT >= 33
                    ? new String[]{LinkService.CONNECT, "android.permission.POST_NOTIFICATIONS"}
                    : new String[]{LinkService.CONNECT}, 1);
        } else fill();
    }

    @Override public void onRequestPermissionsResult(int code, String[] names, int[] answers) {
        if (LinkService.allowed(this)) open(); else fill();
    }

    @Override protected void onStop() {
        main.removeCallbacks(refresh);
        if (bound) unbindService(connection);
        bound = false;
        service = null;
        super.onStop();
    }

    void open() {
        if (bound) return;
        LinkService.start(this);
        bound = bindService(new Intent(this, LinkService.class), connection, BIND_AUTO_CREATE);
    }

    void fill() {
        main.removeCallbacks(refresh);
        list.removeAllViews();
        states.clear();
        if (!LinkService.allowed(this)) {
            list.addView(text("需要「附近的裝置」權限。", 16, 0xFFFFC9A0));
            list.addView(button("打開設定", new Runnable() { public void run() {
                startActivity(new Intent(android.provider.Settings.ACTION_APPLICATION_DETAILS_SETTINGS,
                        android.net.Uri.parse("package:" + getPackageName())));
            }}));
            return;
        }
        if (service == null || !service.ready()) return;
        if (!service.adapter.isEnabled()) {
            list.addView(text("請先打開藍牙，再回來這裡。", 16, 0xFFFFC9A0));
            return;
        }
        laptopButton = button("", new Runnable() { public void run() { chooseLaptop(); }});
        for (final BluetoothDevice device : service.headphones.paired()) {
            final String mac = device.getAddress(), name = name(device);
            LinearLayout card = column();
            GradientDrawable back = new GradientDrawable();
            back.setColor(0xFF2B2740);
            back.setCornerRadius(dp(14));
            card.setBackground(back);
            card.setPadding(dp(16), dp(8), dp(16), dp(12));
            LinearLayout.LayoutParams place = new LinearLayout.LayoutParams(-1, -2);
            place.topMargin = dp(12);
            card.addView(text(name, 18, Color.WHITE));
            TextView state = text("", 15, 0xFFD5D0E4);
            states.put(device, state);
            card.addView(state);
            LinearLayout move = new LinearLayout(this);
            move.addView(action("切到手機", name + " 已切到手機", new LinkService.Job() { public String run() { return service().switcher.toPhone(mac); }}), half());
            move.addView(action("切到電腦", name + " 已切到電腦", new LinkService.Job() { public String run() { return service().switcher.toLaptop(mac); }}), half());
            card.addView(move);
            LinearLayout drop = new LinearLayout(this);
            drop.addView(action("斷開手機", name + " 已從手機斷開", new LinkService.Job() { public String run() { return service().headphones.disconnect(mac); }}), half());
            drop.addView(action("斷開電腦", name + " 已從電腦斷開", new LinkService.Job() { public String run() { return service().switcher.disconnectLaptop(mac); }}), half());
            card.addView(drop);
            list.addView(card, place);
        }
        if (states.isEmpty()) list.addView(text("沒有已配對的耳機。先在藍牙設定配對。", 16, 0xFFFFC9A0));
        list.addView(laptopButton);
        askLaptop();
        main.post(refresh);
    }

    /** The service as it was when the button was pressed; the page may be closed before the job ends. */
    LinkService pressed;
    LinkService service() { return pressed; }

    Button action(final String label, final String success, final LinkService.Job job) {
        return button(label, new Runnable() { public void run() {
            if (service == null || working) return;
            working = true;
            pressed = service;
            result.setText(label + "…");
            service.run(job, new LinkService.Done() { public void done(String problem) {
                working = false;
                result.setTextColor(problem == null ? 0xFFA6E3B0 : 0xFFFFC9A0);
                result.setText(problem == null ? success : problem);
                Log.add(label + ": " + (problem == null ? "ok" : problem));
                show();
                askLaptop();
            }});
        }});
    }

    /** Asks the laptop which headphones it has, without holding up the page. */
    void askLaptop() {
        if (service == null || asking) return;
        asking = true;
        lastAsk = SystemClock.elapsedRealtime();
        final LaptopLink link = service.link;
        new Thread("ask-laptop") { @Override public void run() {
            Map<String, Boolean> answer = null;
            try { answer = Protocol.parseList(link.request("LIST")); } catch (IOException ignored) { }
            final Map<String, Boolean> all = answer;
            main.post(new Runnable() { public void run() {
                asking = false;
                laptopAsked = true;
                laptopStates = all;
                lastAsk = SystemClock.elapsedRealtime();
                show();
            }});
        }}.start();
    }

    void show() {
        if (service == null || !service.ready()) return;
        for (Map.Entry<BluetoothDevice, TextView> e : states.entrySet()) {
            Boolean there = laptopStates == null ? null : laptopStates.get(e.getKey().getAddress());
            String laptop = !laptopAsked ? "查詢中" : laptopStates == null ? "聯絡不到" : there == null ? "沒有配對" : there ? "已連接" : "未連接";
            e.getValue().setText("手機：" + (service.headphones.connected(e.getKey()) ? "已連接" : "未連接") + "　電腦：" + laptop);
        }
        BluetoothDevice laptop = service.link.laptop();
        if (laptopButton != null) laptopButton.setText(laptop == null ? "還沒有配對電腦" : "電腦：" + name(laptop));
    }

    void chooseLaptop() {
        if (service == null) return;
        final List<BluetoothDevice> all = service.link.laptops();
        if (all.isEmpty()) {
            startActivity(new Intent(android.provider.Settings.ACTION_BLUETOOTH_SETTINGS));
            return;
        }
        String[] names = new String[all.size()];
        for (int i = 0; i < names.length; i++) names[i] = name(all.get(i));
        new AlertDialog.Builder(this).setTitle("我的電腦").setItems(names, new DialogInterface.OnClickListener() {
            public void onClick(DialogInterface d, int which) {
                if (service == null) return;
                service.link.choose(all.get(which));
                laptopAsked = false;
                show();
                askLaptop();
            }
        }).show();
    }

    static String name(BluetoothDevice device) {
        String name = device.getName();
        return name == null ? "沒有名字的裝置" : name;
    }

    int dp(int n) { return Math.round(n * getResources().getDisplayMetrics().density); }
    LinearLayout column() { LinearLayout l = new LinearLayout(this); l.setOrientation(LinearLayout.VERTICAL); return l; }
    LinearLayout.LayoutParams half() { return new LinearLayout.LayoutParams(0, -2, 1); }
    TextView text(String s, int size, int color) {
        TextView t = new TextView(this);
        t.setText(s); t.setTextSize(size); t.setTextColor(color); t.setPadding(0, dp(8), 0, dp(4));
        return t;
    }
    Button button(String s, final Runnable tap) {
        Button b = new Button(this);
        b.setText(s); b.setTextSize(17); b.setMinHeight(dp(52)); b.setAllCaps(false);
        b.setOnClickListener(new View.OnClickListener() { public void onClick(View v) { tap.run(); }});
        return b;
    }
}
