Reference copies of WobblyScript.dll, only to compile Host Tools' script calls (HostTools/Scripting/) against.
They are not shipped: the project references them with Private="false", and Host Tools works without WobblyScript.

Built from WobblyScript 1.2.0 before its release, commit 46d5422 (dotnet build -c Release with
-p:ContinuousIntegrationBuild=true and the source folder mapped to /_). They are replaced by the released files before
Host Tools 0.4.0 is tagged.

  net472/WobblyScript.dll  607232 bytes
    sha256 d67d22d1605b7d894c924cc44b2d2de3ab5c5f2fa347d9aec7e389e385c4e861
  net6.0/WobblyScript.dll  608256 bytes
    sha256 9e0c3441c29e8cd51a31c9d831e3e2797df2df02b95b5f453061a042db61c2a4

WobblyScript is licensed under the GNU Lesser General Public License v3.0 (LGPL-3.0), the same licence as Host Tools
(see LICENSE at the repository root). Its source is https://github.com/Wobbly-CWAN/WobblyScript.
