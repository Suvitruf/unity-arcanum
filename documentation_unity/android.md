# Android

The game runs on Android from the same project. Nothing of the original game is in the package: the
player copies their own Arcanum folder to the device and the game reads it where it lies.

## Building

Android has to be the active build target. Switching the target re-imports the whole project, so a
second checkout kept on Android saves that wait.

| Menu item | Package | For |
|---|---|---|
| Arcanum → Build → Android development APK (device, ARM64) | `Builds/Android/arcanum-arm64.apk` | phones and tablets |
| Arcanum → Build → Android development APK (emulator, x86-64) | `Builds/Android/arcanum-x86_64.apk` | the Android emulator on a PC |

Both are development builds (IL2CPP). The outcome is also written to `Builds/Android/build-result.txt`.
The build starts in the `DataBoot` scene; the items refuse to build if the scene list does not begin
with it.

The emulator package uses OpenGL ES only: a development build crashes at start on the emulator's
Vulkan.

The two packages are not interchangeable. A phone or a tablet takes the ARM64 one; the emulator
package holds x86-64 code only, and a phone refuses it with
`INSTALL_FAILED_NO_MATCHING_ABIS`.

## Game data on the device

1. Copy the Arcanum install folder to the device's storage or to its SD card. The game needs
   `arcanum1.dat`, `arcanum2.dat` and `modules/Arcanum.dat`; `arcanum3.dat`, `arcanum4.dat` and `modules/Arcanum.PATCH0` are
   wanted for a complete game.
2. Start the game. On the data screen press **Allow file access** and switch the permission on in the
   system page that opens.
3. Press **Browse...**, open the storage or the card, go to the folder and press **Choose this
   folder**. The folder that holds the `Arcanum` folder works as well.
4. Press **Enter the game**. The folder is remembered; later starts go straight in.

Without the permission the game still finds archives copied over USB into its own folder,
`Android/data/<application id>/files/GameData`.

Android lets an app see that a file in the shared storage exists even when it may not open it. The
data screen therefore opens every archive once: a file that is there but closed to the game is shown
as "found, but the game is not allowed to open it", and the game cannot be entered until the
permission is switched on.

The game asks for "all files access" because everything that reads the data works on file paths.
Google Play grants that permission to few kinds of apps, so this route is for packages installed
directly.

## Where it stands

| Area | State |
|---|---|
| Choosing the folder, reading in place (device storage and SD card) | Works on the emulator (Android 16) |
| World, interface, windows | Work; 60 FPS on the emulator |
| Touch | A tap is the primary click (walking, talking, the interface). The secondary click (attack, look) has four selectable forms — see [Controls](controls.md#touch-screens). No zoom or camera pan yet; an item cannot be used from the inventory by touch |
| Physical devices | Not tried yet |
| Release build | Needs an application id and a signing key |

Code: `Assets/Editor/AndroidBuild.cs` (the menu items), `Assets/Editor/AndroidManifestStorageAccess.cs`
(permissions in the manifest), `Assets/_Game/Scripts/World/AndroidStorage.cs` (permission and storage
volumes), `Assets/_Game/Scripts/Runtime/Boot/` (the data screen and the folder browser),
`Assets/_Game/Scripts/Runtime/Controls/TouchSource.cs` and `TouchGestures.cs` (touch input).
