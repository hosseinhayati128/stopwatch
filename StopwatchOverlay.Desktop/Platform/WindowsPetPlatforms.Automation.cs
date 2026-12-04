using System.Runtime.InteropServices;
using Avalonia;

namespace StopwatchOverlay.Desktop.Platform;

internal sealed partial class WindowsPetPlatforms
{
    internal static PixelRect[]? CaptureControls(nint window)
    {
        try
        {
            const int boundingRectangle = 30001, controlType = 30003, isOffscreen = 30022, ariaRole = 30101;
            const int edit = 50004, menu = 50009, descendants = 4;
            var type = Type.GetTypeFromCLSID(new Guid("e22ad333-b25f-460c-83d0-0581107395c9"), throwOnError: true)!;
            var automation = (IAutomation)Activator.CreateInstance(type)!;
            var timeouts = (IAutomation2)automation;
            timeouts.SetConnectionTimeout(500);
            timeouts.SetTransactionTimeout(500);
            automation.ElementFromHandle(window, out var root);
            automation.CreateCacheRequest(out var cache);
            cache.AddProperty(boundingRectangle);
            automation.CreatePropertyCondition(controlType, edit, out var editors);
            automation.CreatePropertyCondition(controlType, menu, out var menus);
            automation.CreatePropertyCondition(ariaRole, "textbox", out var webTextboxes);
            automation.CreatePropertyCondition(isOffscreen, false, out var onscreen);
            automation.CreateOrCondition(editors, menus, out var nativeControls);
            automation.CreateOrCondition(nativeControls, webTextboxes, out var supported);
            automation.CreateAndCondition(supported, onscreen, out var visible);
            root.FindAllBuildCache(descendants, visible, cache, out var elements);
            elements.GetLength(out int count);
            var bounds = new List<PixelRect>();
            for (int i = 0; i < count; i++)
            {
                elements.GetElement(i, out var element);
                element.GetCachedBoundingRectangle(out var rect);
                if (rect.Right - rect.Left >= 12 && rect.Bottom - rect.Top >= 8)
                    bounds.Add(rect.ToPixelRect());
            }
            return [.. bounds];
        }
        catch (COMException)
        {
            // A provider can disappear when its menu closes or its window scrolls.
            return null;
        }
    }

    // Windows SDK UIAutomationClient.h. The gaps leave unused COM vtable entries in place.
    [ComImport, Guid("30cbe57d-d9d0-452a-ab13-7ac5ac4825ee"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAutomation
    {
        void _VtblGap1_3();
        void ElementFromHandle(nint window, out IElement element);
        void _VtblGap2_13();
        void CreateCacheRequest(out ICacheRequest request);
        void _VtblGap3_2();
        void CreatePropertyCondition(int property, [MarshalAs(UnmanagedType.Struct)] object value, out ICondition condition);
        void _VtblGap4_1();
        void CreateAndCondition(ICondition left, ICondition right, out ICondition condition);
        void _VtblGap5_2();
        void CreateOrCondition(ICondition left, ICondition right, out ICondition condition);
    }

    [ComImport, Guid("34723aff-0c9d-49d0-9896-7ab52df8cd8a"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAutomation2
    {
        void _VtblGap1_58();
        void SetConnectionTimeout(uint milliseconds);
        void _VtblGap2_1();
        void SetTransactionTimeout(uint milliseconds);
    }

    [ComImport, Guid("352ffba8-0973-437c-a61f-f64cafd81df9"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ICondition { }

    [ComImport, Guid("b32a92b5-bc25-4078-9c08-d7ee95c48e03"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ICacheRequest
    {
        void AddProperty(int property);
    }

    [ComImport, Guid("d22108aa-8ac5-49a5-837b-37bbb3d7591e"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IElement
    {
        void _VtblGap1_5();
        void FindAllBuildCache(int scope, ICondition condition, ICacheRequest cache, out IElementArray elements);
        void _VtblGap2_66();
        void GetCachedBoundingRectangle(out NativeRect rect);
    }

    [ComImport, Guid("14314595-b4bc-4055-95f2-58f2e42c9855"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IElementArray
    {
        void GetLength(out int length);
        void GetElement(int index, out IElement element);
    }
}
