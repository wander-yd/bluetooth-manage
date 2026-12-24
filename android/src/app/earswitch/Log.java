package app.earswitch;

import java.text.SimpleDateFormat;
import java.util.*;

/** The last lines of what happened, for the copy button. */
final class Log {
    private static final ArrayDeque<String> lines = new ArrayDeque<>();

    static synchronized void add(String line) {
        android.util.Log.i("EarSwitch", line);
        lines.add(new SimpleDateFormat("HH:mm:ss.SSS ", Locale.US).format(new Date()) + line);
        if (lines.size() > 300) lines.removeFirst();
    }

    static synchronized String all() {
        StringBuilder text = new StringBuilder();
        for (String line : lines) text.append(line).append('\n');
        return text.toString();
    }

    private Log() { }
}
