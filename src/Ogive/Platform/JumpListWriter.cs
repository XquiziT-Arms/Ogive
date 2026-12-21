using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Ogive.Core;

namespace Ogive.Platform;

/// <summary>The taskbar's jump list, "Recent loads", made again from the Library's recent list each
/// time it changes (<see cref="JumpList.Plan"/> picks the items). An item the user took off the list stays off for the
/// rest of the session, as Windows asks. Windows only; a failure just leaves the list as it was.</summary>
[SupportedOSPlatform("windows")]
static class JumpListWriter
{
    static readonly HashSet<string> _removed = new(StringComparer.OrdinalIgnoreCase);

    public static void Write(IEnumerable<RecentLoad> recent)
    {
        if (Environment.ProcessPath is not { } exe) return;
        WinInterop.ICustomDestinationList? list = null;
        try
        {
            if (Type.GetTypeFromCLSID(WinInterop.DestinationListClsid) is not { } type) return;
            list = (WinInterop.ICustomDestinationList)Activator.CreateInstance(type)!;
            var iid = WinInterop.ObjectArrayIid;
            list.BeginList(out _, ref iid, out var removedObj);
            foreach (var path in RemovedPaths((WinInterop.IObjectArray)removedObj)) _removed.Add(path);
            var items = JumpList.Plan(recent, File.Exists, _removed);
            if (items.Count > 0)
            {
                var collection = (WinInterop.IObjectCollection)Activator.CreateInstance(Type.GetTypeFromCLSID(WinInterop.ObjectCollectionClsid)!)!;
                foreach (var item in items) collection.AddObject(Link(exe, item));
                list.AppendCategory(Loc.T("Win.JumpList.Recent"), (WinInterop.IObjectArray)collection);
            }
            list.CommitList();
            list = null;
        }
        catch (Exception e) when (e is COMException or InvalidCastException or NotSupportedException or System.Reflection.TargetInvocationException or UnauthorizedAccessException)
        {
            try { list?.AbortList(); } catch (COMException) { }
        }
    }

    static WinInterop.IShellLinkW Link(string exe, JumpItem item)
    {
        var link = (WinInterop.IShellLinkW)Activator.CreateInstance(Type.GetTypeFromCLSID(WinInterop.ShellLinkClsid)!)!;
        link.SetPath(exe);
        link.SetArguments(JumpList.Arguments(item.Path));
        link.SetDescription(item.Detail);
        link.SetIconLocation(exe, 0);
        var store = (WinInterop.IPropertyStore)link;
        var key = WinInterop.TitleKey;
        var value = WinInterop.PropVariant.Of(item.Title);
        try { store.SetValue(ref key, ref value); store.Commit(); }
        finally { WinInterop.PropVariantClear(ref value); }
        return link;
    }

    /// <summary>The loads the user took off the list: their arguments name them (<see cref="JumpList.Arguments"/>).</summary>
    static IEnumerable<string> RemovedPaths(WinInterop.IObjectArray removed)
    {
        var paths = new List<string>();
        removed.GetCount(out uint count);
        var linkIid = typeof(WinInterop.IShellLinkW).GUID;
        for (uint i = 0; i < count; i++)
        {
            try
            {
                removed.GetAt(i, ref linkIid, out var obj);
                var args = new System.Text.StringBuilder(1024);
                ((WinInterop.IShellLinkW)obj).GetArguments(args, args.Capacity);
                if (JumpList.PathOf(args.ToString()) is { } path) paths.Add(path);
            }
            catch (Exception e) when (e is COMException or InvalidCastException) { }
        }
        return paths;
    }
}
