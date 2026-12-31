package fake.clean;

/** Does nothing special. The scanner has to leave it alone. */
public class Clean implements net.fabricmc.api.ModInitializer {
    @Override
    public void onInitialize() {
        System.out.println("Hello from a harmless mod");
    }
}
