// The stranger tripwire (host, EOS runs only: a DirectIp host isn't advertised). Anyone but our client in the test lobby
// fails the run and the host leaves at once. Its lines give counts only, never names or IDs.
//   Rule A, from the moment the host's session exists: more than one remote connection (one per remote PC).
//   Rule B, from right after case 0: a remote player whose platform key isn't the client's.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using HawkNetworking;
using ModdingToolkit;
using UnityEngine;

namespace HostToolsNetTest
{
    public partial class NetTest
    {
        private bool _watching, _tripped;
        private string _onlyKey;   // rule B's key; null until case 0 got it (rule A alone until then)

        private IEnumerator WatchStrangers()
        {
            _watching = true;
            while (_watching)
            {
                Judge();
                yield return new WaitForSecondsRealtime(2f);
            }
        }

        private void Judge()
        {
            if (!_watching) return;
            int strangers;
            try { strangers = Strangers(); }
            catch (Exception e)
            {
                // A tripwire that can't look protects nobody, so this ends the run too. The type only: the text may hold IDs.
                Trip("stranger tripwire: the lobby can't be read (" + e.GetType().Name + ")");
                return;
            }
            if (strangers > 0) Trip($"stranger tripwire: {strangers} unexpected");
        }

        private int Strangers()
        {
            var hn = HawkNetworkManager.DefaultInstance;
            if (hn == null || !hn.IsConnected() || hn.IsOffline() || !hn.IsServer()) return 0;
            var remote = new HashSet<uint>(Edition.Seq(hn.GetPlayers()).Where(c => c != null && !c.Me).Select(c => unchecked((uint)c.Id)));
            int extra = Math.Max(0, remote.Count - 1);   // rule A
            if (_onlyKey == null) return extra;
            var others = new HashSet<uint>();
            foreach (var p in Net.Players.Where(p => !p.IsLocal))
            {
                string key = ModPlatformId.From(p.Platform, p.PlatformId).Key;
                if (SameKey(key, _onlyKey)) continue;
                // A player outliving its connection (our client on its way out) has no ID to read.
                if (key.Length == 0 && !remote.Contains(p.ConnectionId)) continue;
                others.Add(p.ConnectionId);
            }
            return Math.Max(extra, others.Count);
        }

        private void Trip(string row)
        {
            _watching = false;
            _tripped = true;
            Check(row, false);
            try { LeaveToMainMenu(); }
            catch (Exception e)
            {
                Check("stranger tripwire: leaving the session starts", false, e.GetType().Name);
                try { HawkNetworkManager.DefaultInstance.Disconnect(); } catch (Exception) { }
            }
        }

        /// <summary>Runs <paramref name="e"/> until it ends or the tripwire goes off, which drops it where it is.</summary>
        private IEnumerator UntilTripped(IEnumerator e)
        {
            try { while (!_tripped && e.MoveNext()) yield return e.Current; }
            finally { (e as IDisposable)?.Dispose(); }
        }
    }
}
