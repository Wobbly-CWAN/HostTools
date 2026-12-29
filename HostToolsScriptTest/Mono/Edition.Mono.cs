// The Steam (Mono) side of the calls whose shape differs between the editions. Il2Cpp/Edition.Il2Cpp.cs has the same names.
#pragma warning disable CWAN005, CWAN006
using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;

namespace HostToolsScriptTest
{
    internal static class Edition
    {
        internal static void HookUnityLog(Action<string, LogType> line) => Application.logMessageReceived += (msg, trace, type) => line(msg, type);

        internal static IEnumerable<T> Seq<T>(List<T> l) => l ?? Enumerable.Empty<T>();

        /// <summary>The player an emote wheel belongs to (a protected field of the game's UI element).</summary>
        internal static PlayerController WheelOwner(UIGameplayEmoteWheel w) =>
            AccessTools.Field(typeof(UIPlayerBasedElement), "playerController").GetValue(w) as PlayerController;

        /// <summary>The wheel's menus, the main one and the sub-wheels.</summary>
        internal static List<GameObject> WheelMenus(UIGameplayEmoteWheel w)
        {
            var list = new List<GameObject>();
            if (AccessTools.Field(typeof(UIGameplayEmoteWheel), "emoteWheels").GetValue(w) is Array wheels)
                foreach (var data in wheels)
                    if (AccessTools.Field(data.GetType(), "menu").GetValue(data) is GameObject menu && menu) list.Add(menu);
            return list;
        }
    }
}
