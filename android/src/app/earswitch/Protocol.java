package app.earswitch;

import java.io.*;
import java.util.*;

/** What the phone and the laptop say to each other. Described in windows/src/Protocol.cs; keep them the same. */
final class Protocol {
    static final UUID LAPTOP = UUID.fromString("6f0f3b52-8f0e-4a53-9d5c-3c1a7be0e001");
    static final UUID PHONE = UUID.fromString("6f0f3b52-8f0e-4a53-9d5c-3c1a7be0e002");
    static final int MAX_LINE = 4096;

    /** Headphones on this side. connect and disconnect return null when it worked, or the reason it did not. */
    interface Control {
        /** Address to whether they are connected here. */
        Map<String, Boolean> list();
        String connect(String mac);
        String disconnect(String mac);
    }

    static String answer(String line, Control control) {
        String[] words = (line == null ? "" : line.trim()).split(" ");
        if (words[0].equals("PING")) return "OK";
        if (words[0].equals("LIST")) {
            StringBuilder all = new StringBuilder("OK");
            for (Map.Entry<String, Boolean> e : control.list().entrySet())
                all.append('\t').append(e.getKey()).append('=').append(e.getValue() ? '1' : '0');
            return all.toString();
        }
        if (words.length != 2 || !words[1].matches("([0-9A-F]{2}:){5}[0-9A-F]{2}")) return "ERR 看不懂的指令";
        String error;
        if (words[0].equals("CONNECT")) error = control.connect(words[1]);
        else if (words[0].equals("DISCONNECT")) error = control.disconnect(words[1]);
        else return "ERR 看不懂的指令";
        return error == null ? "OK" : "ERR " + error.replace('\r', ' ').replace('\n', ' ');
    }

    /** Reads the answer to LIST. Null if it isn't one. */
    static Map<String, Boolean> parseList(String answer) {
        String[] parts = answer.split("\t");
        if (!parts[0].equals("OK")) return null;
        Map<String, Boolean> all = new HashMap<>();
        for (int i = 1; i < parts.length; i++) {
            int at = parts[i].indexOf('=');
            if (at > 0) all.put(parts[i].substring(0, at), parts[i].endsWith("=1"));
        }
        return all;
    }

    static String readLine(InputStream in) throws IOException {
        ByteArrayOutputStream line = new ByteArrayOutputStream();
        while (true) {
            int b = in.read();
            if (b < 0 && line.size() == 0) throw new EOFException("closed without an answer");
            if (b < 0 || b == '\n') break;
            if (line.size() >= MAX_LINE) throw new IOException("line too long");
            line.write(b);
        }
        String s = line.toString("UTF-8");
        return s.endsWith("\r") ? s.substring(0, s.length() - 1) : s;
    }

    static void writeLine(OutputStream out, String line) throws IOException {
        out.write((line + "\n").getBytes("UTF-8"));
        out.flush();
    }

    private Protocol() { }
}
