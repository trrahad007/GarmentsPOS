using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ViewFeatures;

namespace GarmentsPOS.Web.Extensions;

/// <summary>Queues a toast for the next page (survives the redirect after a POST).</summary>
public static class ToastExtensions
{
    public const string SuccessKey = "Toast.Success";
    public const string ErrorKey = "Toast.Error";
    public const string InfoKey = "Toast.Info";

    public static void ToastSuccess(this Controller controller, string message) => Set(controller, SuccessKey, message);

    public static void ToastError(this Controller controller, string message) => Set(controller, ErrorKey, message);

    public static void ToastInfo(this Controller controller, string message) => Set(controller, InfoKey, message);

    private static void Set(Controller controller, string key, string message)
    {
        ArgumentNullException.ThrowIfNull(controller);
        controller.TempData[key] = message;
    }

    /// <summary>Reads and removes the queued toasts, in display order.</summary>
    public static IEnumerable<(string Kind, string Message)> TakeToasts(this ITempDataDictionary tempData)
    {
        ArgumentNullException.ThrowIfNull(tempData);
        foreach (var (key, kind) in new[] { (ErrorKey, "error"), (SuccessKey, "success"), (InfoKey, "info") })
        {
            if (tempData[key] is string message && !string.IsNullOrWhiteSpace(message))
            {
                yield return (kind, message);
            }
        }
    }
}
