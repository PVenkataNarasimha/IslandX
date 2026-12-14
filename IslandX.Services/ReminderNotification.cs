using System.Runtime.InteropServices;
using System.Security;
using Windows.Data.Xml.Dom;
using Windows.UI.Notifications;

namespace IslandX.Services;

/// <summary>
/// A note reminder as a Windows notification, so it is seen even away from the island (and lands in the
/// notification center). It uses Windows' reminder style: it stays on screen until dismissed. Installed version
/// only: Windows shows notifications only from an app with a package identity. People who don't want them turn
/// IslandX's notifications off in Windows Settings > System > Notifications.
/// </summary>
public static class ReminderNotification
{
    /// <summary>The notification's title; the island leaves IslandX's own reminders out of its notification feed.</summary>
    public const string Title = "Reminder";

    /// <summary>
    /// What a click on the notification opens: Windows starts IslandX with it (the islandx: link in the package
    /// manifest), and that second start tells the running IslandX to open the reminder.
    /// </summary>
    public const string Link = "islandx:reminder";

    /// <summary>Shows it. Returns why it couldn't, or null.</summary>
    public static string? Show(string text, DateTime at)
    {
        if (!AppPackage.IsPackaged)
        {
            return "Windows notifications need the installed version of IslandX.";
        }
        try
        {
            var xml = new XmlDocument();
            xml.LoadXml(
                $"<toast scenario=\"reminder\" activationType=\"protocol\" launch=\"{Link}\">" +
                "<visual><binding template=\"ToastGeneric\">" +
                $"<text>{Title}</text><text>{SecurityElement.Escape(text)}</text>" +
                $"<text placement=\"attribution\">{SecurityElement.Escape(at.ToString("t", System.Globalization.CultureInfo.CurrentCulture))}</text>" +
                "</binding></visual>" +
                // Windows' own Dismiss button: the reminder style needs one, and it needs nothing from IslandX.
                "<actions><action activationType=\"system\" arguments=\"dismiss\" content=\"\" /></actions>" +
                "</toast>");
            ToastNotificationManager.CreateToastNotifier().Show(new ToastNotification(xml));
            return null;
        }
        catch (Exception e) when (e is COMException or UnauthorizedAccessException or ArgumentException)
        {
            return $"Windows refused the notification: {e.Message}";
        }
    }
}
