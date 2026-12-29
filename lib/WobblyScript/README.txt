Reference copies of WobblyScript.dll, only to compile Host Tools' script calls (HostTools/Scripting/) against.
They are not shipped: the project references them with Private="false", and Host Tools works without WobblyScript.

Taken unchanged from the WobblyScript release v1.0.0
(https://github.com/Wobbly-CWAN/WobblyScript/releases/tag/v1.0.0):

  net472/WobblyScript.dll  from WobblyScript-1.0.0.zip         247808 bytes
    sha256 7afc916235baa94a79550ecc34d11317f8203af44df81928e29badc94064ec2b
  net6.0/WobblyScript.dll  from WobblyScript-IL2CPP-1.0.0.zip  248832 bytes
    sha256 b067c93989282bbc4dd191dd97198e6be5831819c4b472fb5af8abdbf4437c22

WobblyScript is licensed under the GNU Lesser General Public License v3.0 (LGPL-3.0), the same licence as Host Tools
(see LICENSE at the repository root). Its source for these files is the v1.0.0 tag of
https://github.com/Wobbly-CWAN/WobblyScript.
