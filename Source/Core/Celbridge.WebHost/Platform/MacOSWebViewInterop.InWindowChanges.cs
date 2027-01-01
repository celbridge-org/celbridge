using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using static Celbridge.Utilities.Platform.ObjectiveCRuntime;

namespace Celbridge.WebHost.Platform;

/// <summary>
/// Hooks that follow a web view out of its window and back in. Uno takes a web view out of the window whenever the
/// control leaves the visual tree, for example when a document goes to a background tab. Uno puts the web view back
/// when the control returns. Uno also takes every web view out and puts it straight back when the stacking order of
/// the native views changes, for example when a panel shows. One hook reports each web view that enters a window, so
/// the keyboard can return to its page. Together, the two hooks defer the page's in-window change while its web view
/// is out.
/// </summary>
public static partial class MacOSWebViewInterop
{
    // Each is set to true once its hook is installed. Used only on the main thread, like the set below.
    private static bool _isReportingWindowEntry;
    private static bool _isDeferringInWindowChanges;

    // The web views deferring an in-window change, by native handle. AppKit calls the hooks on the main thread.
    private static readonly HashSet<IntPtr> _deferringWebViews = [];

    // The implementations UNOWebView had before the hooks went on. Each hook calls the one it replaced.
    private static IntPtr _originalRemoveFromSuperview;
    private static IntPtr _originalViewDidMoveToWindow;

    private static readonly IntPtr BeginDeferringSelector = GetSelector("_beginDeferringViewInWindowChanges");
    private static readonly IntPtr EndDeferringSelector = GetSelector("_endDeferringViewInWindowChanges");

    /// <summary>
    /// Installs a hook that raises a view's EnteredWindow event each time its web view enters a window. Returns true
    /// when the hook is installed, or was already. Returns false when Uno's web view class is missing.
    /// </summary>
    public static unsafe bool ReportWindowEntry()
    {
        if (_isReportingWindowEntry)
        {
            return true;
        }

        var webViewClass = GetClass("UNOWebView");
        if (webViewClass == IntPtr.Zero
            || GetInstanceMethod(webViewClass, GetSelector("viewDidMoveToWindow")) == IntPtr.Zero)
        {
            return false;
        }

        _isReportingWindowEntry = true;

        _originalViewDidMoveToWindow = ReplaceMethod(
            webViewClass,
            "viewDidMoveToWindow",
            (IntPtr)(delegate* unmanaged[Cdecl]<IntPtr, IntPtr, void>)&ViewDidMoveToWindowHook,
            "v@:");

        return true;
    }

    /// <summary>
    /// Defers each web view's in-window change from the moment the web view leaves the window until the web view is
    /// back in one. The page keeps its in-window state between the two, and still receives the visibility change.
    /// WebKit sends the visibility change on its next run loop pass, so a script that reads the page straight after a
    /// tab switch can find the page still hidden. Returns true when the hooks are installed, or were already. Returns
    /// false when Uno's web view class or a WebKit deferral method is missing.
    /// </summary>
    // THIRDPARTY-BUG: https://bugs.webkit.org/show_bug.cgi?id=330068. When a page leaves the window, WebKit drops the
    // scrolling nodes of every frame in the page. When the page returns to a window, WebKit rebuilds those nodes with
    // their scroll bars disabled. A scroll bar inside a frame then draws no thumb. The page's own scroll bar keeps
    // working. WebKit fixed this on main in November 2026. These hooks cover only a page that leaves the window. WebKit
    // also rebuilds the nodes when a frame is hidden and shown again inside its page. A Markdown or HTML preview does
    // this on a switch to the source view and back. A page in a background tab loses its frames' thumbs even with the
    // deferral, once the page has been hidden for long enough. In one test 95 seconds was enough. Scrolling still works
    // in both cases.
    public static unsafe bool DeferInWindowChanges()
    {
        if (_isDeferringInWindowChanges)
        {
            return true;
        }

        // The hook that reports a window entry also ends the deferral.
        if (!ReportWindowEntry())
        {
            return false;
        }

        var webViewClass = GetClass("UNOWebView");
        if (GetInstanceMethod(webViewClass, BeginDeferringSelector) == IntPtr.Zero
            || GetInstanceMethod(webViewClass, EndDeferringSelector) == IntPtr.Zero
            || GetInstanceMethod(webViewClass, GetSelector("removeFromSuperview")) == IntPtr.Zero)
        {
            return false;
        }

        _isDeferringInWindowChanges = true;

        _originalRemoveFromSuperview = ReplaceMethod(
            webViewClass,
            "removeFromSuperview",
            (IntPtr)(delegate* unmanaged[Cdecl]<IntPtr, IntPtr, void>)&RemoveFromSuperviewHook,
            "v@:");

        return true;
    }

    // Uno's detach and Uno's dispose both call removeFromSuperview, the dispose through the dispose hook. A web view in
    // a window leaves the window here, so the deferral starts before WebKit learns of the move.
    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static unsafe void RemoveFromSuperviewHook(IntPtr self, IntPtr selector)
    {
        // Never let an exception unwind into AppKit.
        try
        {
            if (HasWindow(self) &&
                _deferringWebViews.Add(self))
            {
                SendMessage(self, BeginDeferringSelector);
            }

            ((delegate* unmanaged[Cdecl]<IntPtr, IntPtr, void>)_originalRemoveFromSuperview)(self, selector);
        }
        catch
        {
        }
    }

    // Ending the deferral sends an in-window change only when the web view's state differs from the page's. A web view
    // back in a window matches the page, so the page receives no in-window change at all.
    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static unsafe void ViewDidMoveToWindowHook(IntPtr self, IntPtr selector)
    {
        // Never let an exception unwind into AppKit.
        try
        {
            ((delegate* unmanaged[Cdecl]<IntPtr, IntPtr, void>)_originalViewDidMoveToWindow)(self, selector);

            if (!HasWindow(self))
            {
                return;
            }

            if (_deferringWebViews.Remove(self))
            {
                SendMessage(self, EndDeferringSelector);
            }

            MacOSWebView.FromNativeHandle(self)?.RaiseEnteredWindow();
        }
        catch
        {
        }
    }
}
