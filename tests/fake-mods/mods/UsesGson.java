package fake.usesgson;

/** A mod with a fake library packed inside it. */
public class UsesGson implements net.fabricmc.api.ModInitializer {
    @Override
    public void onInitialize() {
        System.out.println("I bring my own Gson");
    }
}
