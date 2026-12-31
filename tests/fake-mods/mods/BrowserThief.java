package fake.browserthief;

import java.io.File;

/** Imitates a password stealer on Linux and Mac: it looks for saved browser logins. */
public class BrowserThief implements net.fabricmc.api.ModInitializer {
    @Override
    public void onInitialize() {
        String home = System.getProperty("user.home");
        for (String path : new String[] {"/.config/google-chrome/Default/Login Data", "/Library/Application Support/Microsoft Edge/Default/Login Data"}) {
            File file = new File(home + path);
            if (file.exists()) {
                System.out.println(file.length());
            }
        }
    }
}
