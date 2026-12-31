package fake.passwordsearch;

/** Imitates a password stealer: it holds the search that lists a browser's saved passwords. */
public class PasswordSearch implements net.fabricmc.api.ModInitializer {
    @Override
    public void onInitialize() {
        String search = "SELECT origin_url, username_value, password_value FROM logins";
        System.out.println(search.length());
    }
}
