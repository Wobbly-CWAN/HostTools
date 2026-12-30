// The Game Pass (IL2CPP) side of the calls whose shape differs between the editions. Mono/Edition.Mono.cs has the same names.
using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime;
using UnityEngine;

namespace HostToolsScriptTest
{
    internal static class Edition
    {
        internal static void HookUnityLog(Action<string, LogType> line) =>
            Application.add_logMessageReceived(DelegateSupport.ConvertDelegate<Application.LogCallback>(
                new Action<string, string, LogType>((msg, trace, type) => line(msg, type))));

        internal static IEnumerable<T> Seq<T>(Il2CppSystem.Collections.Generic.List<T> l)
        {
            if (l == null) yield break;
            foreach (var x in l) yield return x;
        }

        internal static PlayerController WheelOwner(UIGameplayEmoteWheel w) => w.playerController;

        internal static List<GameObject> WheelMenus(UIGameplayEmoteWheel w)
        {
            var list = new List<GameObject>();
            var wheels = w.emoteWheels;
            if (wheels != null)
                for (int i = 0; i < wheels.Length; i++)
                    if (wheels[i] != null && wheels[i].menu) list.Add(wheels[i].menu);
            return list;
        }
    }
}

// WobblyScript's FriendsOnlyHost.cs, linked into this test, calls this one helper of its own self-test by name.
namespace WobblyScriptSelfTest
{
    internal static class Edition
    {
        internal static System.Collections.Generic.IEnumerable<T> Seq<T>(Il2CppSystem.Collections.Generic.List<T> l) => HostToolsScriptTest.Edition.Seq(l);
    }
}
