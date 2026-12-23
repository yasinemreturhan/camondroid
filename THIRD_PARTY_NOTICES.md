# Third-party software

Telekadraj's own code is under the [MIT License](LICENSE), except the OBS plugin
(`windows/native/obs-plugin.c`), which links to libobs and is under
[GPL-2.0-or-later](LICENSES/GPL-2.0.txt).

| Component | Used in | License |
|---|---|---|
| [OBS Studio / libobs](https://github.com/obsproject/obs-studio) | OBS plugin (headers and dynamic linking, not included) | GPL-2.0-or-later |
| [.NET runtime, ASP.NET Core, Windows Forms](https://github.com/dotnet) | Windows app | MIT |
| [Microsoft WebView2 SDK](https://www.nuget.org/packages/Microsoft.Web.WebView2) | Windows app | BSD-3-Clause |
| Microsoft Edge WebView2 Runtime installer | Windows setup | Microsoft software terms |
| [QRCoder](https://github.com/codebude/QRCoder) | Windows app | MIT |
| [WebRTC](https://webrtc.org), packaged by [webrtc-sdk](https://github.com/webrtc-sdk/android) | Android app | BSD-3-Clause |
| [ZXing Android Embedded](https://github.com/journeyapps/zxing-android-embedded) and [ZXing](https://github.com/zxing/zxing) | Android app | Apache-2.0 |
| [AndroidX, Jetpack Compose](https://developer.android.com/jetpack/androidx) and [Kotlin](https://kotlinlang.org) | Android app | Apache-2.0 |
| [Gradle Wrapper](https://gradle.org) | Android build | Apache-2.0 |
| [Playwright](https://playwright.dev) | Tests | Apache-2.0 |

H.264 may be covered by patents in some countries. Telekadraj ships no H.264 encoder or decoder of its own beyond what these components contain; it asks the phone and Windows for theirs.

## Downloaded on request, not included

- [usbip-win2](https://github.com/vadimgrn/usbip-win2) 0.9.8.1, BSD-2-Clause, (c) Vadym Hrynchyshyn. Telekadraj downloads its setup from GitHub when the user adds the microphone to Windows.
