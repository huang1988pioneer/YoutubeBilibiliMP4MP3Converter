# 專案提交規則

每次完成有檔案變更的任務後，執行相關驗證，檢查差異，只提交本次任務的檔案或區塊。自動將提交推送至 [YoutubeBilibiliMP4MP3Converter](https://github.com/huang1988pioneer/YoutubeBilibiliMP4MP3Converter) 的同名分支，並在回覆中附上提交連結。

## App 交付規則

- 每次更新 App 後，自動發布 GitHub 正式版，確認標記為 Latest。將同一份 Apple Silicon 單檔版 `.app` 放在本機「應用程式」和桌面，核對兩處版本號與執行檔 SHA-256，確認與遠端最新正式版一致。
- App 必須包含專案圖示。確認 macOS 的 `Contents/Resources/AppIcon.icns` 與 `Info.plist` 設定相符，Windows 執行檔內嵌 `Assets/app.ico`，程式視窗使用 `Assets/app-icon.png`。
- 正常啟動只顯示一個主視窗。解析、下載、轉檔和更新時不得彈出額外的背景視窗、終端機或命令提示字元。驗證時使用無視窗方式，結束後不得留下測試視窗或背景程序。
