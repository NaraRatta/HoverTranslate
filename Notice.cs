// 오류와 오래 걸린 일의 결과를 Windows 알림으로 띄운다. 지나가도 알림 센터에 남는다.
using System;
using System.Collections.Generic;
using Microsoft.Win32;
using Windows.Data.Xml.Dom;
using Windows.UI.Notifications;

static class Notice
{
    const string AppId = "HoverTranslate.MouseTranslator";
    static readonly Dictionary<string, DateTime> sent = new Dictionary<string, DateTime>();
    public static Action<string, string> Fallback;   // 알림을 띄울 수 없을 때 대신 쓸 방법(트레이 풍선)

    // 같은 오류가 되풀이될 때 알림이 쌓이지 않게 10분에 한 번만 띄운다.
    public static void ErrorOnce(string title, string text)
    {
        DateTime at;
        if (sent.TryGetValue(title + text, out at) && DateTime.UtcNow - at < TimeSpan.FromMinutes(10)) return;
        sent[title + text] = DateTime.UtcNow;
        Show(title, text);
    }

    public static void Show(string title, string text)
    {
        try
        {
            // 설치 과정이 없는 앱은 이름을 등록해 두어야 알림을 보낼 수 있다.
            using (var k = Registry.CurrentUser.CreateSubKey(@"Software\Classes\AppUserModelId\" + AppId)) k.SetValue("DisplayName", "마우스 번역기");
            var xml = ToastNotificationManager.GetTemplateContent(ToastTemplateType.ToastText02);
            var lines = xml.GetElementsByTagName("text");
            lines[0].AppendChild(xml.CreateTextNode(title)); lines[1].AppendChild(xml.CreateTextNode(text));
            ToastNotificationManager.CreateToastNotifier(AppId).Show(new ToastNotification(xml));
        }
        catch (Exception) { if (Fallback != null) Fallback(title, text); }
    }
}
