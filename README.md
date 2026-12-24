# 耳機切換

在一部或多部 Android 手機和 Windows 電腦之間，一鍵切換藍牙耳機。兩邊都可以操作。

- `windows/`：電腦右下角的小程式，C#，不需要安裝，用 Windows 內建的 .NET Framework。
- `android/`：手機 App，Java，Android 8 以上。

## 怎麼用

1. 在藍牙設定裡，手機和電腦互相配對一次。耳機也要分別和兩邊配對過。
2. 電腦執行 `EarSwitch.exe`，右下角會出現耳機圖示。
3. 手機安裝 `EarSwitch.apk`，打開一次並允許「附近的裝置」。
4. 按「切到手機」或「切到電腦」。

## 原理

手機和電腦直接用藍牙（RFCOMM）溝通，不需要 Wi-Fi，只有已配對的裝置連得上。每次一行指令、一行回答，格式寫在 `windows/src/Protocol.cs`。
切換時先請一邊放開耳機，再由另一邊連接。

- Windows：向藍牙音訊驅動程式送 `KSPROPERTY_ONESHOT_RECONNECT` / `KSPROPERTY_ONESHOT_DISCONNECT`，再看音訊裝置的狀態確認結果。
- Android：沒有公開的方法，所以用隱藏的 `connect` / `disconnect`，系統更新後可能失效。

## 建置

- 電腦：在 Windows 執行 `windows\build.cmd`，或在 Linux 用 Mono 執行 `windows/build.sh`（會先跑測試）。
- 手機：`KEY=簽名檔 KEYPASS=密碼 android/build.sh`。簽名檔不放在這裡；換了簽名檔，就要先移除舊版才能安裝。

## 檢查電腦端

`EarSwitch.exe --list 結果.txt` 只列出找到的裝置，不會改變任何連接。記錄在 `%APPDATA%\EarSwitch\log.txt`。
