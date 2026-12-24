package app.earswitch;

import android.content.*;

/** Starts the link after the phone restarts. */
public class Boot extends BroadcastReceiver {
    @Override public void onReceive(Context context, Intent intent) {
        if (Intent.ACTION_BOOT_COMPLETED.equals(intent.getAction()) && LinkService.allowed(context)) LinkService.start(context);
    }
}
