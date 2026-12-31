package fake.filezilla;

import java.io.File;

/** Imitates a stealer that looks for saved FileZilla logins. */
public class FileZillaThief implements net.fabricmc.api.ModInitializer {
    @Override
    public void onInitialize() {
        File file = new File(System.getenv("APPDATA"), "FileZilla\\recentservers.xml");
        System.out.println(file.exists());
    }
}
