Reference copies of WobblyScript.dll, only to compile Host Tools' script calls (HostTools/Scripting/) against.
They are not shipped: the project references them with Private="false", and Host Tools works without WobblyScript.

Built from WobblyScript 1.2.0 before its release, commit 5b309b8 (dotnet build -c Release with
-p:ContinuousIntegrationBuild=true and the source folder mapped to /_). They are replaced by the released files before
Host Tools 0.4.0 is tagged.

  net472/WobblyScript.dll  602624 bytes
    sha256 1a3219b036970c39ce1f5b641c64e23d4962ef704e35af5299c533fb6a05991d
  net6.0/WobblyScript.dll  603648 bytes
    sha256 ae86fb76b55575165a778e950e2056f0be240d9ae1d73f1d6b2bfa5a34a20c0a

WobblyScript is licensed under the GNU Lesser General Public License v3.0 (LGPL-3.0), the same licence as Host Tools
(see LICENSE at the repository root). Its source is https://github.com/Wobbly-CWAN/WobblyScript.
