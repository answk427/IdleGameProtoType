using System;
using System.IO;
using System.Text;
using System.Xml;

// Android 자동 백업(Auto Backup)을 끈다(docs/SERVER_DESIGN.md 8-20 알려진 한계, 2026-11-30 결정).
// 세이브는 서버에만 있고 지금 서버는 기기 안의 가짜 서버라, 그 DB가 앱 데이터에 있다. 자동 백업을 켜 두면 앱을 다시 설치할 때 예전 시점의
// 앱 데이터가 되살아나 "서버"가 몰래 예전으로 돌아간다(S24에서 실제로 봤다). 진짜 서버라면 기기에는 백업할 가치가 있는 것이 없다.
// Unity가 만드는 매니페스트에는 allowBackup이 없어(기본값 true) launcher 매니페스트의 <application>에 android:allowBackup="false"를 넣는다.
// 매니페스트 템플릿을 프로젝트에 복사해 두지 않으려고(Unity가 바꾸면 따라가지 못한다) 만들어진 뒤에 고친다.
// 기기에 남길 설정이 생기면 끄는 대신 백업 규칙(dataExtractionRules)으로 세이브 폴더만 빼는 쪽으로 바꾼다.
public static class AndroidAutoBackupOff
{
    private const string AndroidNamespace = "http://schemas.android.com/apk/res/android";

    // 매니페스트 글에 android:allowBackup="false"를 넣은(이미 있으면 false로 바꾼) 글. <application>이 없으면 예외(빌드를 멈춘다).
    // 시험이 부르는 순수 함수다.
    public static string Apply(string manifestXml)
    {
        if (string.IsNullOrEmpty(manifestXml)) throw new ArgumentException("매니페스트가 비어 있습니다.", nameof(manifestXml));

        var document = new XmlDocument { PreserveWhitespace = true };
        document.LoadXml(manifestXml);
        XmlElement application = document.DocumentElement?["application"];
        if (application == null) throw new InvalidOperationException("매니페스트에 <application>이 없어 자동 백업을 끌 수 없습니다.");

        application.SetAttribute("allowBackup", AndroidNamespace, "false");

        var settings = new XmlWriterSettings { Encoding = new UTF8Encoding(false), Indent = false };
        using (var stream = new MemoryStream())
        {
            using (XmlWriter writer = XmlWriter.Create(stream, settings)) document.Save(writer);
            return new UTF8Encoding(false).GetString(stream.ToArray());
        }
    }

    // Unity가 만든 Gradle 프로젝트의 launcher 매니페스트 경로(unityLibraryPath = 콜백이 주는 unityLibrary 폴더).
    public static string LauncherManifestPath(string unityLibraryPath) =>
        Path.GetFullPath(Path.Combine(unityLibraryPath, "..", "launcher", "src", "main", "AndroidManifest.xml"));
}

#if UNITY_ANDROID
// 빌드가 Gradle 프로젝트를 만든 직후에 launcher 매니페스트를 고친다. 찾지 못하거나 고치지 못하면 빌드를 멈춘다(자동 백업이 켜진 채로 나가지 않게).
public sealed class AndroidAutoBackupOffHook : UnityEditor.Android.IPostGenerateGradleAndroidProject
{
    public int callbackOrder => 0;

    public void OnPostGenerateGradleAndroidProject(string path)
    {
        string manifest = AndroidAutoBackupOff.LauncherManifestPath(path);
        if (!File.Exists(manifest))
            throw new UnityEditor.Build.BuildFailedException($"[AndroidAutoBackupOff] launcher 매니페스트를 찾지 못해 자동 백업을 끄지 못했습니다: {manifest}");
        try
        {
            File.WriteAllText(manifest, AndroidAutoBackupOff.Apply(File.ReadAllText(manifest)), new UTF8Encoding(false));
        }
        catch (Exception e) when (!(e is UnityEditor.Build.BuildFailedException))
        {
            throw new UnityEditor.Build.BuildFailedException($"[AndroidAutoBackupOff] 자동 백업을 끄지 못했습니다: {e.Message}");
        }
        UnityEngine.Debug.Log("[AndroidAutoBackupOff] launcher 매니페스트에 android:allowBackup=\"false\"를 넣었습니다.");
    }
}
#endif
