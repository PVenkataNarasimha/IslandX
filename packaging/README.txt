IslandX - Dynamic Island for Windows

Install:   double-click Install.cmd
Uninstall: Settings > Apps > IslandX > Uninstall, or double-click Uninstall.cmd

Install.cmd asks once for administrator permission: IslandX is signed with its
own certificate (IslandX.cer), and Windows installs a package only when its
certificate is trusted. Everything else installs for your user only.

The package also brings one firewall rule: it lets IslandX on your phone connect
(port 47811). IslandX listens there only while you have the phone link on
(Settings > Phone; it is off at first).

After this one installation, IslandX updates itself from its GitHub Releases
(Settings > Updates): no need to download or reinstall it again.

Needs Windows 10 (version 2004) or Windows 11, 64-bit. No .NET install needed.

Your settings, themes, notes and screen time are kept in
%LOCALAPPDATA%\IslandX, the same folder a copy run from a folder uses.
Uninstall.cmd asks whether to delete them.
