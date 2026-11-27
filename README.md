# Install Lockyaw Voice Chat in Unity

> Requires **Unity 6 (6000.0 or newer)** and **Git** installed on your computer.

1. Open your Unity project.
2. Go to **Window → Package Management → Package Manager**.
3. Click the **+** button in the top-left corner.
4. Select **Install package from Git URL…**
5. Paste this URL:

```text
https://github.com/Walter-Hulsebos/Lockyaw.VoiceChat.git#stable
```

6. Click **Install**.
7. Wait for Unity to download and import the package.

The package will appear as **Lockyaw Voice Chat** in the Package Manager.

## Set up voice chat

The 0.3.0 Git package ships without importable samples. To add voice to an existing Netcode for GameObjects project, open **Tools > Lockyaw > Voice Chat > Setup Assistant**. Select your **Network Manager** and **Player Prefab**, then click **Configure Player Prefab** (or **Configure and Assign Player Prefab** to assign it to the selected manager).

## Steam and Steam Deck

For automatic Steam voice delivery, install Steamworks.NET and the community **Steam Networking Sockets** transport for Netcode for GameObjects. Set that transport on the NetworkManager, initialize Steamworks before starting Netcode, and keep Steam callbacks running while connected.

Voice uses a dedicated Steam Networking Messages channel. Reserve channel 37 for voice, or set `VoiceNetworkOptions.SteamVirtualPort` to another available channel on both peers.

Windows builds on Steam Deck through Proton use the included Windows x64 capture binary. Native Linux and macOS capture binaries must be built separately; see [native capture setup](Native~/README.md).
