package app.earswitch;

import java.io.*;
import java.util.*;

/** Runs on an ordinary Java, without Android. */
public class Tests {
    static int passed, failed;
    static void same(Object want, Object got, String what) {
        if (Objects.equals(want, got)) { passed++; return; }
        failed++;
        System.out.println("FAIL " + what + ": want " + want + ", got " + got);
    }

    static class Fake implements Protocol.Control, Switcher.Link {
        List<String> steps = new ArrayList<>();
        Map<String, String> laptop = new HashMap<>();
        String connectError;
        boolean away;
        public Map<String, Boolean> list() {
            Map<String, Boolean> m = new LinkedHashMap<>();
            m.put("01:02:03:04:05:FF", true); m.put("00:00:00:00:00:01", false);
            return m;
        }
        public String connect(String mac) { steps.add("local connect"); return connectError; }
        public String disconnect(String mac) { steps.add("local disconnect"); return null; }
        public String request(String line) throws IOException {
            if (away) throw new IOException("away");
            String verb = line.split(" ")[0];
            steps.add("laptop " + verb);
            return laptop.containsKey(verb) ? laptop.get(verb) : "OK";
        }
    }

    public static void main(String[] args) throws IOException {
        String mac = "01:02:03:04:05:FF";
        Fake f = new Fake();
        same("OK", Protocol.answer("PING", f), "ping");
        // The same text as the Windows test expects.
        String list = "OK\t01:02:03:04:05:FF=1\t00:00:00:00:00:01=0";
        same(list, Protocol.answer("LIST", f), "list");
        same(new HashMap<>(f.list()), Protocol.parseList(list), "parse list");
        same(null, Protocol.parseList("ERR x"), "parse error");
        same("OK", Protocol.answer("CONNECT " + mac, f), "connect");
        f.connectError = "a\nb";
        same("ERR a b", Protocol.answer("CONNECT " + mac, f), "error on one line");
        same("ERR 看不懂的指令", Protocol.answer("CONNECT", f), "no mac");
        same("ERR 看不懂的指令", Protocol.answer("FORMAT " + mac, f), "unknown verb");
        same("ERR 看不懂的指令", Protocol.answer(null, f), "empty");

        f = new Fake();
        same(null, new Switcher(f, f).toPhone(mac), "to phone");
        same("[laptop DISCONNECT, local connect]", f.steps.toString(), "to phone steps");
        f = new Fake(); f.away = true;
        same(null, new Switcher(f, f).toPhone(mac), "to phone, laptop away");
        f = new Fake();
        same(null, new Switcher(f, f).toLaptop(mac), "to laptop");
        same("[laptop PING, local disconnect, laptop CONNECT]", f.steps.toString(), "to laptop steps");
        f = new Fake(); f.away = true;
        same(true, new Switcher(f, f).toLaptop(mac).startsWith("沒有切換"), "to laptop, laptop away");
        same("[]", f.steps.toString(), "phone keeps them");
        f = new Fake(); f.laptop.put("CONNECT", "ERR x");
        same("手機已斷開，但電腦沒連上：x", new Switcher(f, f).toLaptop(mac), "laptop refused");
        f = new Fake(); f.laptop.put("DISCONNECT", "ERR y");
        same("電腦：y", new Switcher(f, f).disconnectLaptop(mac), "laptop can't disconnect");

        InputStream in = new ByteArrayInputStream("OK 好\r\nrest".getBytes("UTF-8"));
        same("OK 好", Protocol.readLine(in), "read line");
        same((int) 'r', in.read(), "nothing past the line is taken");
        System.out.println(passed + " passed, " + failed + " failed");
        if (failed > 0) System.exit(1);
    }
}
