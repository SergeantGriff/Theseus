package ioc; public class A { public static void init(){ java.io.File f=new java.io.File("PLACEHOLDER_IOC"); if(f.exists()) System.out.println(f.length()); } }
