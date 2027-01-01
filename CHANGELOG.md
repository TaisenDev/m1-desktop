# Changelog

## 0.3.2

- Limit outstanding USB frames to three once the viewer acknowledges playback queue submissions.
- Signal decoder backpressure to Windows and disable delayed TCP writes for feedback.
- Update both apps for feedback. Older viewers still receive video without acknowledgements.

## 0.3.1

- Keep the virtual display and USB session alive while recovering from capture loss on fullscreen transitions.
- Recheck the secondary output before restarting capture.
- Reduce NVENC buffering, use variable bitrate and send each video packet in one USB write.
- Show measured outgoing FPS in the tray. Static content can produce fewer frames.

## 0.3.0

- Double-click m1-desktop.exe to start in the Windows notification area without a console.
- Right-click the tray icon to check USB status, choose Left or Right, or exit.
- Automatically wait for the viewer after a disconnect and prevent duplicate senders.
- Existing iPad viewers remain compatible.

## 0.2.2

- Windows now asks for elevation automatically when you launch the sender.
- Start either device first. The sender waits for USB and the Mini viewer, retrying every two seconds.
- Startup errors stay visible when launched from Explorer.
- The existing iPad viewer remains compatible.

## 0.2.1

- Windows and iPad now use English prompts and error messages.
- Press **L** or **R** in the Windows side selector to move the iPad. The original I and D shortcuts still work.
- GitHub Releases now includes a Windows x64 bundle, two iPad installation formats and SHA-256 checksums.

## 0.2.0

- Pinch to zoom from 1× to 4× and pan locally on the iPad.
- Choose left or right placement and restore it on reconnect.
- Restart capture after a side change invalidates the Windows capture session.

## 0.1.1

- Added a Cydia package and a temporary Windows display that closes with the sender.
- Added USB device discovery through Apple’s multiplexing service.

## 0.1.0

- Introduced USB video streaming from Windows to the first-generation iPad mini using H.264 NVENC.
- Keep the iPad awake while the viewer is open.
