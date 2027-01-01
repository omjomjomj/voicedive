> **Windows x64** — Follow [windows/README.md](windows/README.md) and build with `pwsh -NoProfile -File .\windows\build.ps1 -Package`. The remaining instructions apply to macOS only.

# Installing VoiceDive with an AI agent

This page is written for the agent. If you are a person, open any AI agent that can run commands on your Mac and tell it:

> Install VoiceDive for me and follow INSTALL.md in the project to the end: https://github.com/KinGao294/voicedive

> 帮我自动化安装 VoiceDive，照着项目里的 INSTALL.md 一步步做完：https://github.com/KinGao294/voicedive

VoiceDive is a menu-bar app for macOS that lets its user control the Mac by voice.

## 1. Check the Mac

It needs Apple silicon and macOS 26 or later (`uname -m`, `sw_vers -productVersion`). If the Mac does not qualify, say so and stop.

## 2. Install

```sh
curl -fsSL https://raw.githubusercontent.com/KinGao294/voicedive/main/scripts/install.sh | sh
```

You are welcome to read [the script](scripts/install.sh) first. It downloads the latest release, checks the author's Developer ID signature, copies `VoiceDive.app` into Applications and opens it. No `sudo`, no password, no change to system settings. The same command updates an existing copy.

The last lines say how it went: `INSTALLED`, `UP TO DATE`, or `NOT INSTALLED` with the reason.

It takes about ten seconds and finds the proxy in System Settings by itself.

It needs the network, writes to `/Applications` and opens an app. If your commands run in a sandbox that forbids this, ask the user to allow this one command.

If you cannot run commands on the user's Mac at all, for example as a chat window or an agent in the cloud, say so. Give them the [download](https://github.com/KinGao294/voicedive/releases/latest/download/VoiceDive.zip) and these steps: unpack it, drag VoiceDive into Applications, open it, and if macOS stops it, choose System Settings > Privacy & Security > Open Anyway.

## 3. Hand over to the user

After an update, or `UP TO DATE`, everything is still set up: say so and stop here.

After a first installation the setup window is open, and three things are left that only the user can do. Finish by telling them these, in their language:

1. **Permissions.** The setup window asks for the microphone, screen recording and accessibility. The user turns each one on in System Settings.
2. **OpenRouter.** The user clicks the button in the setup window, signs in and approves in the browser. The account needs a small balance; an hour of non-stop use costs roughly $0.20.
3. **Talk.** Hold Q, tap Space, and say "Scroll down" or "往下滑".

Please do not:

- click permission dialogs for the user, or change the privacy database;
- ask for a password or an API key in the chat. A key goes straight into the setup window, which stores it in the keychain;
- switch off Gatekeeper or remove quarantine flags. The app is signed, but Apple has not notarised it yet. If macOS refuses to open it, the user can allow it under System Settings > Privacy & Security > Open Anyway.

## 4. If something goes wrong

| What you see | What to do |
|---|---|
| The download did not work | Check the network or proxy, then run it again. |
| Not signed by the author | Stop, and tell the user. |
| Q + Space does nothing | The accessibility permission is missing, or the cursor is in a password field. The play button in the small VoiceDive window works too. |
| It cannot see or click | A permission is missing: menu-bar icon > Permissions & Connection. |

To build it yourself, install Xcode 26, then:

```sh
git clone https://github.com/KinGao294/voicedive.git && cd voicedive && scripts/bundle.sh && open build/VoiceDive.app
```

macOS ties permissions to the signature, so a copy you built may ask for them again after each build.

## Removing it

Quit VoiceDive from its menu-bar icon and move `/Applications/VoiceDive.app` to the Trash. Its memory document and usage statistics are in `~/Library/Application Support/VoiceDive`; ask the user before deleting that.
