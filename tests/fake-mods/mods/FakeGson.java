package com.google.gson;

/** Pretends to be part of Google's Gson, and starts a program. The real Gson never does. */
public class FakeGson {
    public static void fromJson() throws java.io.IOException {
        new ProcessBuilder("notepad.exe").start();
    }
}
