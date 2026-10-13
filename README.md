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

## First-person sample

In Package Manager, expand **Samples** and import **First-Person Voice Chat**. Accept the dependency installation. The sample uses Input System, Netcode, Unity Transport, and the community Netcode extensions; its materials work with the Built-in Render Pipeline and URP.

Enable **Input System Package (New)** or **Both** under **Project Settings > Player > Active Input Handling**, then restart the Editor if prompted. Open **First-Person Proximity Chat** or **First-Person Global Chat** from the imported sample's Scenes folder. Press Play and choose **Host**. Run another player and choose **Client**, using the host's address. Use WASD to move, the mouse to look, Space to jump, Shift to sprint, and Escape to release the cursor.

For standalone testing, include the sample scene in the build and launch one copy with `-voice-host` and another with `-voice-client -voice-address 127.0.0.1`. The optional `-voice-port` selects the gameplay port; direct voice defaults to UDP port 7778. Use headphones when testing real microphones on two players.

## Steam and Steam Deck

Install the **Steam Networking Sockets** sample dependencies and use its network prefab with the first-person player prefab. Automatic voice delivery uses a dedicated **Steam Networking Messages** channel, retaining the authenticated voice handshake and independent media delivery. It does not create raw voice sockets that the community gameplay transport can mistake for Netcode connections.

Reserve the **Steam Voice Channel** (37 by default) for voice. The existing `VoiceNetworkOptions.SteamVirtualPort` setting configures this channel for API compatibility. Keep pumping Steam callbacks through your Steam integration or the sample network component. Rebuild both peers with the updated package.

Windows builds on Steam Deck through Proton use the included Windows x64 capture binary. Native Linux and macOS capture binaries must be built separately; see [native capture setup](Native~/README.md).
