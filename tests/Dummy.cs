// A short-lived process with a recognised executable name, used by Check.exe scan.
class Dummy {
    static void Main() { System.Threading.Thread.Sleep(5400); }
}
