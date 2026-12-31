Reference copies of WobblyScript.dll, only to compile Host Tools' script calls (HostTools/Scripting/) against.
They are not shipped: the project references them with Private="false", and Host Tools works without WobblyScript.

Built from WobblyScript 1.2.0 before its release, commit 32da6fb (dotnet build -c Release with
-p:ContinuousIntegrationBuild=true and the source folder mapped to /_). They are replaced by the released files before
Host Tools 0.4.0 is tagged.

  net472/WobblyScript.dll  588800 bytes
    sha256 23a3022b18ecb89b24b20d2ef9a68f1b2dbb18c659b2f44bcc38b516de6a8b4c
  net6.0/WobblyScript.dll  589824 bytes
    sha256 e4ce811443ab520e9e30d4ab19c170a9099b914e08c1c99d9dd38e1fa5513142

WobblyScript is licensed under the GNU Lesser General Public License v3.0 (LGPL-3.0), the same licence as Host Tools
(see LICENSE at the repository root). Its source is https://github.com/Wobbly-CWAN/WobblyScript.
