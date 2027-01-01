<img src="ios/Resources/Icon.png" width="76" alt="m1">

# m1-desktop

Use a first-generation iPad mini as a 1024 × 768 extended Windows desktop over USB. Drag a window across the edge of your main display to move it onto the iPad.

[Download the latest release](https://github.com/TaisenDev/m1-desktop/releases/latest) · [Changelog](CHANGELOG.md)

## Choose your downloads

| Package | Use |
| --- | --- |
| Windows x64 ZIP | Extract the entire archive. Keep `m1-desktop.exe` and `monitor.exe` together. |
| iPad armv7 DEB | Install through a compatible package manager on a jailbroken iPad. |
| iPad armv7 IPA | Requires signing and provisioning for the target device before installation. |

Choose one iPad package. The viewer targets 32-bit iOS 8–9.

## Install from Cydia

Open **Sources → Edit → Add** and enter the following URL.

```text
https://taisendev.github.io/m1-desktop/
```

Install **m1-desktop**. Future updates appear in Cydia after refreshing sources.

## Windows setup

1. Install Apple Mobile Device Support. Connect the unlocked iPad with a USB data cable and trust the PC. Connect only one Apple device.
2. Install [FFmpeg](https://www.gyan.dev/ffmpeg/builds/) with `ddagrab` and `h264_nvenc` at `C:\Program Files\FFmpeg\bin\ffmpeg.exe`. The sender requires NVIDIA H.264 hardware encoding.
3. Extract the [signed Virtual Display Driver x64 package](https://github.com/VirtualDrivers/Virtual-Display-Driver/releases/tag/26.12.3). Run `pnputil /add-driver MttVDD.inf` in its folder as administrator. Copy the supplied settings template to `C:\VirtualDisplayDriver\vdd_settings.xml`. Configure one display, a single global refresh rate of 60 Hz and one 1024 × 768 mode at 60 Hz.
4. Start with one active physical display. Launch `m1-desktop.exe` and accept the Windows elevation prompt. Open Mini in landscape on the iPad. Either app can start first. The virtual display appears on the left by default. Right-click the m1-desktop icon in the notification area and choose **Exit** to quit. Check the hidden icons menu if necessary. Disconnecting USB returns the sender to standby.

## Controls

- **Position** — Right-click the tray icon and select **Left** or **Right**. Windows remembers your choice. Video may pause briefly during the switch.
- **Zoom** — Spread two fingers to zoom up to 4×, drag to pan and pinch back to 1× for the full desktop. Gestures stay on the iPad. The screen stays awake while Mini is open.
- **Manual capture** — `m1-desktop.exe 1 30` streams existing DXGI output 1 at up to 30 FPS. This bypasses automatic display creation and selection. Verify the output index first.

## Troubleshooting

If Mini stays on *Waiting for USB*, keep the viewer in the foreground and check Apple Mobile Device Service. If the second display is missing, check the driver settings, administrator permissions and number of active monitors. The default 60 FPS setting limits capture. Actual playback depends on the iPad decoder and system load.

## Build and release

GitHub Actions builds the Windows .NET 8 sender and native helper with MSVC, and the iPad viewer with Theos. Update the package version in `ios/control`, the bundle versions in `ios/Resources/Info.plist` and the changelog before pushing a matching `vX.Y.Z` tag. The release job packages both builds and publishes their checksums.
