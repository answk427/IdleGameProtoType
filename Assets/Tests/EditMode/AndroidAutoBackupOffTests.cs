using System;
using System.Linq;
using System.Reflection;
using System.Xml;
using NUnit.Framework;

// Android 자동 백업 끄기(docs/SERVER_DESIGN.md 8-20): launcher 매니페스트의 <application>에 android:allowBackup="false". 이미 있으면 false로,
// 다른 속성과 다른 요소는 그대로, 두 번 해도 같다, <application>이 없으면 멈춘다(빌드가 백업이 켜진 채로 나가지 않게).
// 에디터 스크립트(어셈블리 정의 없음)라 리플렉션으로 부른다(DataCellTests와 같은 방법).
[TestFixture]
public class AndroidAutoBackupOffTests
{
    private const string AndroidNs = "http://schemas.android.com/apk/res/android";

    // Unity 6000.4가 만든 launcher 매니페스트 그대로(2026-11-30 빌드에서 가져옴).
    private const string UnityLauncherManifest =
        "<?xml version=\"1.0\" encoding=\"utf-8\"?>\n" +
        "<manifest android:installLocation=\"preferExternal\" xmlns:android=\"http://schemas.android.com/apk/res/android\" xmlns:tools=\"http://schemas.android.com/tools\">\n" +
        "  <application android:icon=\"@mipmap/app_icon\" android:label=\"@string/app_name\" />\n" +
        "  <supports-screens android:smallScreens=\"true\" android:normalScreens=\"true\" android:largeScreens=\"true\" android:xlargeScreens=\"true\" android:anyDensity=\"true\" />\n" +
        "</manifest>\n";

    private static string Apply(string xml)
    {
        Type type = AppDomain.CurrentDomain.GetAssemblies()
            .Where(a => a.GetName().Name == "Assembly-CSharp-Editor")
            .Select(a => a.GetType("AndroidAutoBackupOff"))
            .FirstOrDefault(t => t != null);
        Assert.IsNotNull(type, "AndroidAutoBackupOff(에디터 스크립트)를 찾지 못했다");
        try
        {
            return (string)type.GetMethod("Apply", BindingFlags.Public | BindingFlags.Static).Invoke(null, new object[] { xml });
        }
        catch (TargetInvocationException e)
        {
            throw e.InnerException;
        }
    }

    private static XmlElement Application(string xml)
    {
        var document = new XmlDocument();
        document.LoadXml(xml);
        return document.DocumentElement["application"];
    }

    [Test]
    public void UnitysManifest_GetsAllowBackupFalse_AndKeepsEverythingElse()
    {
        string result = Apply(UnityLauncherManifest);
        XmlElement application = Application(result);

        Assert.AreEqual("false", application.GetAttribute("allowBackup", AndroidNs));
        Assert.AreEqual("@mipmap/app_icon", application.GetAttribute("icon", AndroidNs));
        Assert.AreEqual("@string/app_name", application.GetAttribute("label", AndroidNs));
        StringAssert.Contains("installLocation=\"preferExternal\"", result);
        StringAssert.Contains("<supports-screens", result);
        Assert.AreEqual(1, result.Split(new[] { "allowBackup" }, StringSplitOptions.None).Length - 1, "한 번만");
    }

    [Test]
    public void AnExistingTrue_BecomesFalse_AndApplyingTwiceIsTheSame()
    {
        string withTrue = UnityLauncherManifest.Replace("<application ", "<application android:allowBackup=\"true\" ");
        string once = Apply(withTrue);
        Assert.AreEqual("false", Application(once).GetAttribute("allowBackup", AndroidNs));
        Assert.AreEqual(once, Apply(once), "두 번 해도 같다");
    }

    [Test]
    public void NoApplication_StopsTheBuild()
    {
        Assert.Throws<InvalidOperationException>(() =>
            Apply("<?xml version=\"1.0\" encoding=\"utf-8\"?><manifest xmlns:android=\"http://schemas.android.com/apk/res/android\" />"));
        Assert.Throws<ArgumentException>(() => Apply(""));
    }
}
