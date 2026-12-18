# YoutubeOrBilibiliMP3Converter v1.5.28

Avalonia 桌面應用：將 **YouTube** 或 **Bilibili** 影片網址轉換成 **MP4 / MP3**（本機使用 `yt-dlp` + `ffmpeg`）。

[![60 秒宣傳影片，介紹 YouTube 與 Bilibili 影音轉換工作台](docs/images/promo-zh-TW.png)](https://raw.githubusercontent.com/huang1988pioneer/YoutubeBilibiliMP4MP3Converter/main/docs/media/promo-zh-TW-60s.mp4)

[觀看 60 秒宣傳影片](https://raw.githubusercontent.com/huang1988pioneer/YoutubeBilibiliMP4MP3Converter/main/docs/media/promo-zh-TW-60s.mp4) · 繁體中文，1080p，示範連結預覽、選擇格式、批次下載與轉換紀錄。

[工作台](docs/images/converter-workspace.png)預設採用淺色主題。右上角可切換深色或跟隨系統，程式會記住選擇。

## 功能

- 在首頁貼上連結前後，都可以選「MP4（1080p 或以下）」或「MP3」，再按下載或 Enter。MP4 會為每支影片挑選不超過 1080p 的最高可用畫質，原片最高為 720p 就下載 720p。選「之後再選」會先顯示格式選單。
- 首頁和播放清單共用輸出格式，切換後立即記住，下次開啟自動套用，不必先下載。選「之後再選」時，單次下載選的格式不會改變這個偏好。首次使用預設「之後再選」，從舊版升級則沿用已記錄的 MP4 或 MP3。
- 可連續貼上多個 YouTube / Bilibili 連結，以空格或換行分隔，或用「貼上」分次追加。按「查看格式」後選一次 MP4 或 MP3，即依輸入順序處理。
- 貼上 YouTube 播放清單或 Bilibili 合集、系列連結，按「查看播放清單」。影片預設全選，可取消勾選、修改輸出格式，再按下載或「選擇格式」。每支影片各存一個檔案，檔名前會加上清單編號。
- 貼上 Bilibili 空間的「合集和系列」網址（網址格式為 space.bilibili.com/使用者編號/lists），可先勾選一份或多份清單，再按「查看影片」。多份清單中的相同影片連結只會處理一次。
- YouTube 單支影片網址若帶有清單參數，預設只轉該支影片。可在「設定」勾選「YouTube 影片網址含清單時，也列出整份播放清單」。
- 在「設定」以關鍵字搜尋 YouTube 與 Bilibili，點選結果即可查看可用格式。點選最近使用的關鍵字可再次搜尋。
- 解析網址：顯示標題、時長、觀看次數、上傳日期
- 輸出格式：MP4（480P / 720P / 1080P / 4K）或 MP3
- 下載或轉換失敗時，結果頁會列出每筆失敗項目的原始編號、標題（如有）、連結、格式和原因。批次可只保留失敗的連結，播放清單可只勾選失敗的影片。點選失敗項目的藍色底線網址，就會用預設瀏覽器開啟該筆連結。
- 首頁可按「預覽連結」先看過所有貼上的連結：每則連結一張卡片，顯示標題、平台、時長與封面縮圖（來源沒有封面時就顯示「無預覽圖」），讀不到時會顯示原因。預覽不會開始下載，確認後再按下載。
- 轉換時顯示下載進度百分比、速度與預估剩餘時間。下載中、單支完成頁與批次完成頁都會在影片標題或檔名左側顯示 88 × 50 的縮圖。批次下載時，縮圖會隨目前影片切換。沒有圖片時，文字會靠左對齊。批次完成頁會逐支列出檔名和可用的封面縮圖，點選該列即可開啟檔案。失敗項目也會顯示可用的縮圖，並保留原因和重試操作。
- 「轉換紀錄」會保留每筆結果的封面網址，開啟紀錄時載入縮圖。舊紀錄可從原檔的內嵌封面或 YouTube 來源標籤找回圖片。沒有圖片或載入失敗時只顯示文字。
- **字幕搭配**（預設關閉）：可選下載中文優先字幕為外掛 `.srt`；MP4 並內嵌字幕軌；MP3 另產生 `.lrc` 歌詞檔
- 「紀錄」在本機保留最近 100 筆轉換結果（含解析失敗）及 20 組最近連結，重開程式後仍可查看、開啟檔案或重新解析。按「清除紀錄」再按「確認清除」，會清空這些紀錄，已下載的檔案、設定與搜尋紀錄都會保留。

## 執行

```bash
dotnet run
```

## 下載（GitHub Releases）

| 檔案 | 平台 | 說明 |
|------|------|------|
| `…-win-x64.exe` | Windows x64 | 單一執行檔，下載後直接執行 |
| `…-osx-arm64.dmg` | macOS Apple Silicon | 開啟後把 App 拖進「應用程式」 |
| `…-osx-x64.dmg` | macOS Intel | 同上 |
| `…-linux-x64` | Linux x64 | 單一執行檔（`chmod +x` 後執行） |
| `…-osx-arm64.zip` / `…-osx-x64.zip` | macOS | `.app` 壓縮檔，解壓後拖進「應用程式」 |
| `…-win-x64.zip` / `….tar.gz` | Windows / 各平台 | 資料夾版，內容與上面相同 |

macOS 版未經 Apple 公證，第一次開啟若被擋，請在 App 上按右鍵 →「打開」。

建置全部發佈檔：`./build-release.sh`（輸出到 `dist/`）。

## 安裝配套工具（yt-dlp + ffmpeg）

程式啟動時若偵測到缺少工具，首頁會顯示「還差轉檔工具」提示：

- **一鍵安裝**：已安裝 Homebrew 的 Mac 或具備 WinGet 的 Windows 可直接在 App 內安裝，進度及錯誤會顯示在首頁。尚未安裝 Homebrew 的 Mac 可使用「複製指令」手動安裝。
- **複製指令**：想自己操作時，複製後貼到終端機執行。
- **重新檢查**：安裝完成後回到程式即會自動偵測，不需重啟。

macOS 手動安裝：

```bash
brew install yt-dlp ffmpeg
```

### 更新 yt-dlp

在「設定」按「更新 yt-dlp」。遇到 YouTube 403 或 yt-dlp 版本過舊的警告時，也可以從「沒有完成」畫面直接更新。更新完成後，這個畫面會顯示版本，按「重新查看格式」即可沿用原本的連結。

程式會辨識 macOS 的 Homebrew 和 Windows 的 WinGet 安裝路徑，透過對應的套件管理工具更新。其他版本會嘗試使用 yt-dlp 內建更新功能，若不支援，請用原本的安裝方式更新。

## Windows 使用前安裝

第一次使用前，請先安裝轉檔需要的兩個小工具。只要照下面做一次就好。

1. 按鍵盤的 `Windows` 鍵。
2. 輸入 `終端機` 或 `Terminal`。
3. 在「終端機」上按右鍵，選擇「以系統管理員身分執行」。
4. 複製下面這行指令，貼到終端機裡，然後按 Enter：

```powershell
winget install yt-dlp.yt-dlp Gyan.FFmpeg
```

5. 如果畫面問你是否同意，輸入 `Y`，再按 Enter。
6. 等安裝完成後，關掉終端機。
7. 重新開啟「YoutubeOrBilibiliMP3Converter」，就可以開始使用。

如果 Windows 顯示找不到 `winget`，請先從 Microsoft Store 更新或安裝「應用程式安裝程式」。

## 建置 Windows EXE

```powershell
powershell -ExecutionPolicy Bypass -File .\build-windows.ps1
```

預設輸出：`publish\win-x64\YoutubeOrBilibiliMP3Converter.exe`。

Windows ARM：

```powershell
powershell -ExecutionPolicy Bypass -File .\build-windows.ps1 -Runtime win-arm64
```

## 發佈 Windows / macOS / Linux

推送 `v主版號.次版號.修訂號` 格式的 Git 標籤後，GitHub Actions 會核對標籤、專案與 macOS 版本，執行回歸測試並打包。驗證通過後會自動建立 GitHub Release，附上下載檔與 `SHA256SUMS.txt`。建議使用附註標籤（`git tag -a`），附註內容會成為發佈說明。

若標籤已推送但尚未建立 Release，可從 GitHub Actions 的「Release」工作流程選擇「Run workflow」，在 `main` 分支輸入原標籤重新打包發佈。

若要在本機打包，請在 macOS 執行下列指令。

```bash
./build-release.sh
```

輸出在 `dist/`：

| 檔案 | 平台 |
|------|------|
| `YoutubeOrBilibiliMP3Converter-v*-win-x64.zip` | Windows x64 |
| `YoutubeOrBilibiliMP3Converter-v*-osx-arm64.tar.gz` | macOS Apple Silicon |
| `YoutubeOrBilibiliMP3Converter-v*-osx-x64.tar.gz` | macOS Intel |
| `YoutubeOrBilibiliMP3Converter-v*-linux-x64.tar.gz` | Linux x64 |

## macOS 設定

```bash
brew install yt-dlp ffmpeg
```

若程式內的更新失敗，使用 Homebrew 安裝的版本可在終端機手動更新。

```bash
brew upgrade yt-dlp
```

會員或需登入的影片，請匯出 `cookies.txt` 後在「設定」的 Cookies 欄位匯入。

## 使用方式

1. 在「影片連結」貼上網址。多個網址可以空格或換行分隔。
2. 確認首頁下方的輸出資料夾，需要時按「變更」選擇位置。
3. 按「查看格式」或 Enter 解析連結。
4. 點選所需的 MP4 畫質或 MP3 即開始轉換。也可用方向鍵選擇格式，再按 Enter 確認。

### 搜尋說明

- **YouTube**：透過本機 `yt-dlp`（`ytsearchN:關鍵字`）
- **Bilibili**：優先使用 B 站官方搜尋 API；失敗時再嘗試 `yt-dlp bilisearch`
- 結果會過濾：僅保留**標題或介紹**含完整關鍵字的影片（避免只沾邊、不相關的推薦）

## 注意事項

播放清單、合集與頻道列表的實測結果及待實作範圍，見[解析可行性評估（2026-10-31）](docs/playlist-channel-feasibility-2026-10-31.md)。此文件為評估紀錄，尚未新增逐片勾選介面。

YouTube 影片 / 播放清單、Bilibili 影片會由 `yt-dlp` 處理。Bilibili 會自動使用瀏覽器 headers，並在可用時讀取 Firefox / Chrome / Edge cookies。部分私人、地區限制、會員或需登入的影片仍可能失敗。

範例 Bilibili 網址：

```text
https://www.bilibili.com/video/BV158dfBAEbH/
https://www.bilibili.com/video/BV15hdfBaECr/
https://www.bilibili.com/video/BV1q4dfBNE8X/
```

## App 圖示

圖示以向量繪製，原始碼在 `tools/IconGen`。修改後重新產生 `Assets/AppIcon.icns`、`Assets/app-icon.png`、`Assets/app.ico`：

```bash
cd tools/IconGen && dotnet run -- out full && iconutil -c icns out/AppIcon.iconset -o ../../Assets/AppIcon.icns && cp out/app-icon.png out/app.ico ../../Assets/
```

舊版貓咪圖示可從 v1.3.0 取回（`git show v1.3.0:Assets/app-icon.png`）。
