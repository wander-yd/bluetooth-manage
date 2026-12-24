package app.earswitch;

import java.io.IOException;

/** The order of steps for moving headphones between the sides. Each method returns null when it worked, or what went wrong. */
final class Switcher {
    /** Sends one request line to the laptop and returns its answer. */
    interface Link { String request(String line) throws IOException; }

    private final Protocol.Control local;
    private final Link laptop;

    Switcher(Protocol.Control local, Link laptop) { this.local = local; this.laptop = laptop; }

    String toPhone(String mac) {
        // The laptop may be off, and then it isn't holding the headphones, so carry on without it.
        // RELEASE also makes it pass the request on to the other phones.
        String laptopProblem = ask("RELEASE " + mac);
        String error = local.connect(mac);
        if (error == null) return null;
        return error + (laptopProblem == null ? "" : "\n電腦：" + laptopProblem);
    }

    String toLaptop(String mac) {
        // Check first: with no laptop to take over, letting go would only leave the headphones unconnected.
        String problem = ask("PING");
        if (problem != null) return "沒有切換。電腦：" + problem;
        String error = local.disconnect(mac);
        if (error != null) return error;
        problem = ask("CONNECT " + mac);
        return problem == null ? null : "手機已斷開，但電腦沒連上：" + problem;
    }

    String disconnectLaptop(String mac) {
        String problem = ask("DISCONNECT " + mac);
        return problem == null ? null : "電腦：" + problem;
    }

    private String ask(String line) {
        try {
            String answer = laptop.request(line);
            if (answer.equals("OK") || answer.startsWith("OK\t")) return null;
            return answer.startsWith("ERR ") ? answer.substring(4) : "回覆不正確";
        } catch (IOException e) {
            return "聯絡不到（請確認電腦藍牙已開、小程式正在執行）";
        }
    }
}
