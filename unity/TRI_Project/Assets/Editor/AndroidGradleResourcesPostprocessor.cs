using System.IO;
using System.Xml.Linq;
using UnityEditor;
using UnityEditor.Android;
using UnityEngine;

public sealed class AndroidGradleResourcesPostprocessor : IPostGenerateGradleAndroidProject
{
    private const string SplashBackgroundColor = "#FF231F20";
    private const string IconBackgroundColor = "#101820";
    private const string IconForegroundColor = "#54E0C7";

    // Run after Meta/OVR postprocessors, which also rewrite exported Android resources.
    public int callbackOrder => 10000;

    public void OnPostGenerateGradleAndroidProject(string path)
    {
        var unityLibraryRes = Path.Combine(path, "unityLibrary", "src", "main", "res");
        var launcherRes = Path.Combine(path, "launcher", "src", "main", "res");

        UpsertValueResource(Path.Combine(unityLibraryRes, "values", "strings.xml"), "string", "app_name", PlayerSettings.productName);
        UpsertValueResource(Path.Combine(unityLibraryRes, "values", "colors.xml"), "color", "app_icon_bg", IconBackgroundColor);
        UpsertValueResource(Path.Combine(unityLibraryRes, "values", "colors.xml"), "color", "app_icon_fg", IconForegroundColor);
        UpsertValueResource(Path.Combine(unityLibraryRes, "values", "colors.xml"), "color", "staticSplashScreenBackgroundColor", SplashBackgroundColor);
        UpsertValueResource(Path.Combine(unityLibraryRes, "values", "colors.xml"), "color", "windowSplashScreenAnimatedIconColor", "@android:color/transparent");
        UpsertValueResource(Path.Combine(unityLibraryRes, "values", "colors.xml"), "color", "windowSplashScreenIconBackgroundColor", "@android:color/transparent");

        WriteText(
            Path.Combine(unityLibraryRes, "drawable", "app_icon_background.xml"),
            "<?xml version=\"1.0\" encoding=\"utf-8\"?>\n" +
            "<shape xmlns:android=\"http://schemas.android.com/apk/res/android\" android:shape=\"rectangle\">\n" +
            "    <solid android:color=\"@color/app_icon_bg\" />\n" +
            "</shape>\n");

        WriteText(
            Path.Combine(unityLibraryRes, "drawable", "app_icon_foreground.xml"),
            "<?xml version=\"1.0\" encoding=\"utf-8\"?>\n" +
            "<vector xmlns:android=\"http://schemas.android.com/apk/res/android\"\n" +
            "    android:width=\"108dp\"\n" +
            "    android:height=\"108dp\"\n" +
            "    android:viewportWidth=\"108\"\n" +
            "    android:viewportHeight=\"108\">\n" +
            "    <path\n" +
            "        android:fillColor=\"@color/app_icon_fg\"\n" +
            "        android:pathData=\"M54,16c-20.99,0 -38,17.01 -38,38s17.01,38 38,38 38,-17.01 38,-38 -17.01,-38 -38,-38zM54,28c14.36,0 26,11.64 26,26S68.36,80 54,80 28,68.36 28,54 39.64,28 54,28z\" />\n" +
            "    <path\n" +
            "        android:fillColor=\"@color/app_icon_bg\"\n" +
            "        android:pathData=\"M54,38c-8.84,0 -16,7.16 -16,16s7.16,16 16,16 16,-7.16 16,-16 -7.16,-16 -16,-16z\" />\n" +
            "</vector>\n");

        WriteText(
            Path.Combine(unityLibraryRes, "mipmap-anydpi-v26", "app_icon.xml"),
            "<?xml version=\"1.0\" encoding=\"utf-8\"?>\n" +
            "<adaptive-icon xmlns:android=\"http://schemas.android.com/apk/res/android\">\n" +
            "    <background android:drawable=\"@drawable/app_icon_background\" />\n" +
            "    <foreground android:drawable=\"@drawable/app_icon_foreground\" />\n" +
            "</adaptive-icon>\n");

        UpsertValueResource(Path.Combine(launcherRes, "values", "colors.xml"), "color", "staticSplashScreenBackgroundColor", SplashBackgroundColor);
        UpsertValueResource(Path.Combine(launcherRes, "values", "colors.xml"), "color", "windowSplashScreenAnimatedIconColor", "@android:color/transparent");
        UpsertValueResource(Path.Combine(launcherRes, "values", "colors.xml"), "color", "windowSplashScreenIconBackgroundColor", "@android:color/transparent");

        Debug.Log("Injected Android Gradle resources for Unity launcher/unityLibrary export.");
    }

    private static void WriteText(string path, string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        File.WriteAllText(path, content);
    }

    private static void UpsertValueResource(string path, string elementName, string resourceName, string value)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path));

        XDocument document;
        if (File.Exists(path))
        {
            document = XDocument.Load(path);
            if (document.Root == null)
            {
                document = new XDocument(new XElement("resources"));
            }
        }
        else
        {
            document = new XDocument(new XElement("resources"));
        }

        var root = document.Root;
        var element = FindResourceElement(root, elementName, resourceName);
        if (element == null)
        {
            root.Add(new XElement(elementName, new XAttribute("name", resourceName), value));
        }
        else
        {
            element.Value = value;
        }

        document.Save(path);
    }

    private static XElement FindResourceElement(XElement root, string elementName, string resourceName)
    {
        foreach (var element in root.Elements(elementName))
        {
            var attribute = element.Attribute("name");
            if (attribute != null && attribute.Value == resourceName)
            {
                return element;
            }
        }

        return null;
    }
}
