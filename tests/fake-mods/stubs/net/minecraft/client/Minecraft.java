package net.minecraft.client;

public class Minecraft {
    public static Minecraft getInstance() {
        return new Minecraft();
    }

    public User getUser() {
        return new User();
    }
}
