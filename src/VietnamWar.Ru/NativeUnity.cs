using System.Runtime.InteropServices;
using Il2CppInterop.Runtime;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace VietnamWar.Ru;

internal static class NativeUnity
{
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate IntPtr SceneNameCall(int handle);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate IntPtr TextCall(IntPtr component);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void SetObjectCall(IntPtr component, IntPtr value);

    private static readonly SceneNameCall? GetSceneName = Resolve<SceneNameCall>("UnityEngine.SceneManagement.Scene::GetNameInternal(System.Int32)");
    private static readonly TextCall? GetMeshText = Resolve<TextCall>("UnityEngine.TextMesh::get_text()");
    private static readonly TextCall? GetMeshFont = Resolve<TextCall>("UnityEngine.TextMesh::get_font()");
    private static readonly SetObjectCall? SetMeshFont = Resolve<SetObjectCall>("UnityEngine.TextMesh::set_font(UnityEngine.Font)");

    private static int sceneHandle = int.MinValue;
    private static string sceneName = "";

    public static string ActiveScene()
    {
        var handle = SceneManager.GetActiveScene().handle;
        if (handle != sceneHandle)
        {
            sceneHandle = handle;
            sceneName = GetSceneName is null ? "" : IL2CPP.Il2CppStringToManaged(GetSceneName(handle)) ?? "";
        }
        return sceneName;
    }

    public static string? MeshText(TextMesh mesh) =>
        GetMeshText is null ? null : IL2CPP.Il2CppStringToManaged(GetMeshText(mesh.Pointer));

    public static void EnsureMeshFont(TextMesh mesh, string value)
    {
        if (SetMeshFont is null || !Plugin.Cyrillic)
            return;
        IntPtr pointer = GetMeshFont?.Invoke(mesh.Pointer) ?? IntPtr.Zero;
        if (Plugin.HasCyrillic(pointer == IntPtr.Zero ? null : new Font(pointer), value))
            return;
        SetMeshFont(mesh.Pointer, Plugin.Cyrillic!.Pointer);
        var renderer = mesh.GetComponent<MeshRenderer>();
        if (renderer)
            renderer.material = Plugin.Cyrillic.material;
    }

    private static T? Resolve<T>(string signature) where T : Delegate
    {
        IntPtr address = IL2CPP.il2cpp_resolve_icall(signature);
        if (address == IntPtr.Zero)
        {
            Plugin.Logger.LogDebug($"Unity API: {signature} отсутствует в этой сборке.");
            return null;
        }
        return Marshal.GetDelegateForFunctionPointer<T>(address);
    }
}
