# VoiceDive Windows 工作紀錄

## 2027-01-01 · Windows 首頁教學 · Asia/Taipei

- 基準為 main 的 `2726e3f`。首頁改用臺灣繁體中文，以 Windows v1.1 可攜版為主要入口，加入控制台、口令、設定、常用詞、畫面、點擊預覽六張實際介面截圖。點擊預覽取自專用的測試視窗，無使用者桌面內容、帳戶資料或金鑰。
- 操作教學涵蓋離線使用、聽寫、快捷鍵、常用詞、OCR、OpenRouter、視覺操作、資料管理及疑難排解。原版 macOS 說明移至 README.macOS.md，內容與 9cbafe3 的原始 README 相同。英文文件的語言連結已同步。
- PowerShell 7.7.0、Git 2.52.0、GitHub CLI 2.86.0。以 GitHub Markdown 預覽核對六張 PNG、五個表格、圖說、相對路徑和段落連結。使用 v1.1 的口令解析器核對範例，未執行指令。公開下載兩個 v1.1 ZIP 均回傳 HTTP 200，SHA-256 與已發布的資產及本機檔案一致。
- 僅修改說明文件與圖片，未變更程式、版本標籤或 Release。需要復原時可從 2726e3f 取回首頁或還原本次文件提交。

## 2027-01-01 · GitHub 正式發布 · Asia/Taipei

- [VoiceDive v1.1 for Windows](https://github.com/omjomjomj/voicedive/releases/tag/v1.1) 於 15:08:17（UTC+8）公開，Release ID 為 `506221693`，發布時為 Latest，非草稿、非預覽版。附註標籤 `v1.1` 指向 [c0d0822](https://github.com/omjomjomj/voicedive/commit/c0d08223ff786176660921ec8878883e58907ded)。保留原有 macOS 版及其安裝流程。
- 使用 Git 2.52.0、GitHub CLI 2.86.0 與 PowerShell 7.7.0。發佈前核對可攜版 3 個檔案與獨立原始碼 24 個檔案，從原始碼 ZIP 解壓後再次建置，通過 527 項核心檢查。先上傳至草稿並核對 GitHub 資產摘要，公開後再用未登入的下載網址驗證。兩個網址均回傳 HTTP 200，ZIP 可開啟，SHA-256 與原始檔及 GitHub 一致。
- [可攜版 ZIP](https://github.com/omjomjomj/voicedive/releases/download/v1.1/VoiceDive-Windows-x64.zip) 共 94,181 bytes，SHA-256 為 `9e2085b60a9d41ded0d99dfb8180daa9abae890522c913f2acc8ddeeb74ff675`。
- [Windows 原始碼 ZIP](https://github.com/omjomjomj/voicedive/releases/download/v1.1/VoiceDive-Windows-Source.zip) 共 82,236 bytes，SHA-256 為 `b4445d06283ca8be54b82dd6088405aab22903e2873219fc82700802b6f94044`。
- 此發布紀錄於標籤建立後補記。復原同版可依標籤或附件，回到移植前的原始碼可參考 `9cbafe3`。未簽章、真人麥克風、Windows 11 與線上模型等限制見下節。

## 2027-01-01 · 1.1 畫面辨識 · Asia/Taipei

### 本次變更

- 在既有本機 `windows-port` 修改上繼續開發。保留原版 Swift 與其他使用者檔案，未推送遠端。已補上 1.0 尚缺的前景視窗視覺辨識。使用 Windows 10 x64 19045、.NET Framework 4.8.1、Framework64 csc 4.8.9232.0 及 pwsh 7.7.0。建置直接引用系統 WinMetadata，不需另裝套件。
- 新增「畫面」頁、讀字及明確朗讀、圖片問答、定位、單次點擊、最多六步的視覺操作。以 PrintWindow 擷取前景用戶端區域，UI Automation 提供元件與狀態，Windows OCR 提供文字框，長邊 1,280 像素 JPEG 供預覽及模型使用。逐次按需擷取，無背景錄影或整個桌面備援。保留文字 AI 路徑，新增獨立開關與模型 ID，舊設定預設不分享圖片。
- 每次傳送與操作均分開確認。視覺操作接受受限 JSON 動作、正規化座標與本機候選 ID。檢查焦點、視窗位置、像素變化、可見密碼欄、敏感文字、目標所屬與遮擋。普通回答沒有動作權限。用戶端不記錄截圖，圖形測試只存合成視窗的預覽。
- 調整 Windows 按鈕缺少 IsPassword 屬性時的辨識。未明確宣告安全的 Edit 和 Document 仍拒絕輸入。修正中文 OCR 字間空格、手動操作與畫面失效保護、巢狀控制項比對，另允許模型只回傳一個完整的 Markdown JSON 區塊。

### 測試與限制

- `pwsh -NoProfile -File .\windows\build.ps1 -GuiTest -SpeechTest` 通過當時 525 項核心、70 項語音／OCR／模擬 HTTP、54 項桌面檢查。最後加入 JSON 圍欄和夾雜指令文字的兩項測試後，`-Test` 及 `-Package` 均通過 527 項核心檢查。
- zh-Hant-TW OCR 實際讀出測試圖片中的「台北車站」、「VoiceDive 2027」及「Search」。Microsoft Hanhan Desktop 合成語速 -2 的固定模式逐字正確且達門檻 18/19，含聽寫模式 20/25。未使用真人麥克風。
- 專用 WinForms 視窗實測未聚焦密碼欄拒絕擷取、預覽、UIA Search 按鈕點擊、重新擷取及第二輪判斷。模擬端點另以 JPEG 像素偵測無文字的紅色圖示，回傳 0–1000 座標，實際滑鼠命中目標。期間若有手動輸入或焦點切換，測試會停止，已在桌面空閒時重測通過。
- OpenRouter 呼叫由記憶體中的 HTTP 測試替身接收，沒有發送真實畫面或使用付費金鑰。真實模型的辨識品質、費用、網路與帳戶狀態、Windows 11、混合 DPI 實機及特殊繪圖程式尚未驗證。負座標、邊界與比例有程式測試。若要驗收線上服務，在「設定」儲存自有金鑰，於「畫面」啟用支援圖片的模型後，用不含個資的內容執行「看畫面」並確認預覽。

### 交付與復原

- `build/VoiceDive.exe`、`build/VoiceDive-Windows-x64.zip` 和 `build/VoiceDive-Windows-Source.zip` 為本機未簽章版本。原始碼 ZIP 包含 windows 目錄、LICENSE 及 wave.svg。以雜湊核對壓縮內容，解壓原始碼至隔離目錄後再執行 `-Package` 驗證。
- 停用時在「畫面」取消勾選並儲存。原 1.0 可攜版、原始碼與說明已保存在 `build/before-vision`，若要復原先關閉程式、保留設定及現有程式碼，再從備份取回所需版本。未更改系統服務、語言套件或開機啟動。

## 2027-01-01 · 1.0 初版 · Asia/Taipei

- 以 `omjomjomj/voicedive` 的 `9cbafe3ea746c2e975093fda0f9b9ee4ae16786d` 為基準。原始工作樹乾淨，在本機建立 `windows-port`，保留原有 Swift 程式碼及 macOS 打包流程。原儲存庫未附工作紀錄，於此記錄 Windows 版。沒有發布 GitHub Release、推送或變更遠端設定。
- 新增 `windows/src`、`windows/tests`、`windows/build.ps1`、`windows/app.manifest` 與操作說明。三份根目錄文件新增 Windows 導引。以原專案波形圖產生 Windows 多尺寸圖示，隨附原版 LICENSE。
- 平台為 Windows 10 x64 19045、.NET Framework 4.8.1（Release 533325）、Framework64 C# 編譯器 4.8.9232.0、PowerShell 7.7.0 及 Git 2.52.0。Windows PowerShell 5.1 在此電腦禁止執行腳本，使用既有的 pwsh，未變更系統政策或安裝額外相依套件。

### 實作與驗證

- 繁中 WinForms 控制台、通知區、非搶焦點提示、全域快捷鍵、SAPI 本機辨識與合成、文字口令、UI Automation、Win32 輸入、常用詞，以及預設關閉的 OpenRouter 問答與白名單導覽。
- `pwsh -NoProfile -File .\windows\build.ps1 -GuiTest -SpeechTest` 使用專用測試視窗與合成語音。實測註冊的繁中引擎為 MS-1028-80-DESK，語音為 Microsoft Hanhan Desktop。全句聽寫會與固定口令競爭，改用口令前綴加聽寫。語速 -2 的合成樣本逐字吻合且通過門檻的數量為固定口令 15/16、含聽寫 16/20。這組樣本不能推估使用者實際準確率。
- Windows 測試環境未使用真人麥克風、真實 OpenRouter 金鑰、付費要求或外部訊息。以模擬 HTTP 確認請求與回覆處理、測試金鑰確認使用者範圍 DPAPI。尚未實測 Windows 11、實體麥克風和線上服務。不同程式的 UI Automation 支援度不一，無法確認目標時會停止。原版畫面理解、自動傳送、微信紅包、雙模型路由未移植。
- `pwsh -NoProfile -File .\windows\build.ps1 -Package` 在 build 產出可攜 ZIP 與未簽章的 x64 執行檔，逐項驗證 ZIP 雜湊。執行程式使用 asInvoker，無須管理員權限。根目錄三份文件的原始備份已比對 Git 基準，`git diff --check` 通過。

- 最終驗證通過 442 項核心檢查、48 項語音及模擬連線檢查、29 項互動桌面檢查。測試專用視窗驗證了繁中輸入、選取文字讀取、防止覆寫、焦點變更、密碼欄拒絕、按鈕呼叫、取消與長文預覽。測試器使用 WinForms 同步內容，避免非 UI 執行緒註冊快捷鍵失敗。已確認 Ctrl + Alt + Space 和 Ctrl + Alt + Enter 可註冊，確認事件透過測試訊息模擬。未使用真人按鍵或音訊。
- Windows 獨立原始碼壓縮檔包含本目錄、授權及所需 wave.svg。從解壓根目錄使用相同的 -Package 指令可重建。

### 復原

退出 VoiceDive 即停止聆聽並解除快捷鍵，程式不註冊自動啟動或常駐服務。本機設定及常用詞在 `%LOCALAPPDATA%\VoiceDive`，復原前先保留現有檔案，再使用對應的 .bak。原版 Swift 檔無變更。原始說明文件在 build 的 *.original 與 Git 基準可取回。若要保留 Windows 修改，請先保存 windows 目錄與三份根目錄文件。
