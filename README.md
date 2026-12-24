# PPT 簡報畫筆工具列 (PptAnnotator)

專為 PowerPoint 簡報與觸控大屏設計的 Windows 工具列程式。

## 主要功能
- **放映自動顯示**：偵測到 PowerPoint 放映時自動於畫面底部出現工具列，結束放映自動隱藏。
- **滑鼠穿透模式**：點擊 PPT 超連結、動畫、影片或翻頁不受影響。
- **畫筆 / 螢光筆選單**：點擊「畫筆」展開上方選單，可切換一般筆 / 螢光筆、細 / 中 / 粗與 8 種常用顏色。
- **局部橡皮擦**：採用 `EraseByPoint`，只擦掉滑鼠或手指經過的地方。
- **手掌擦除**：大面積觸控（例如整支手掌貼上螢幕）自動切換為大型橡皮擦並顯示範圍圓圈。
- **全清**：清除目前投影片的全部筆跡。
- **上下頁與筆跡隨頁保留**：依投影片 `SlideID` 分別保存筆跡，切換上下頁自動切換對應筆跡。
- **可橫向拖曳工具列**：按住把手 `⋮⋮` 或空白處可左右拖動工具列。
- **本次放映隱藏**：暫時隱藏工具列（下次放映會自動恢復；也可用全域快速鍵 `Ctrl+Shift+T` 或系統匣叫回）。
- **離開放映選擇是否寫入 PPT**：支援「寫入原 PPT」、「另存 `_筆記` 複本」與「不寫入直接離開」，並以高畫質透明 PNG 圖層寫入對應投影片。
- **開機自啟與系統匣常駐**：安裝後自動設定開機啟動並常駐工作列右下角箭頭區（系統匣）。
- **完整設定視窗**：在系統匣圖示或工具列按右鍵，可開啟「設定...」修改所有參數，或「結束程式」。

## 產生 `.exe` 安裝檔

### 方式一：在 Windows 本機一鍵打包
1. 確認已安裝 [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)。
2. 在專案目錄開啟 PowerShell，執行：
   ```powershell
   .\scripts\build-installer.ps1
   ```
   （腳本會自動發布並呼叫 Inno Setup 6，若未安裝 Inno Setup 會自動嘗試透過 `winget` 安裝。）
3. 完成後，安裝檔會產生在 `dist\PptAnnotator-Setup-1.2.2.exe`。

### 方式二：透過 GitHub Actions 自動編譯
將此專案推送至 GitHub 後，GitHub Actions（`.github/workflows/build-windows.yml`）會自動在 Windows 環境編譯並產生兩個下載產物：
- `PptAnnotator-Setup-EXE`（安裝檔 `PptAnnotator-Setup-1.2.2.exe`）
- `PptAnnotator-Portable-win-x64`（免安裝綠色版）

## v1.2.1 修復
- 修復工具列按鈕滑鼠點可以、觸控點沒反應：工具列與全螢幕標註 overlay 都是 Topmost，舊版每 350ms 重新對齊視窗會打亂兩者上下順序，overlay 蓋到工具列上；滑鼠在選擇模式靠穿透還點得到，觸控卻被全螢幕 InkCanvas 攔截。現在只在放映視窗大小真的改變時才對齊，並明確把工具列保持在 overlay 上層（不搶 PowerPoint 焦點）；另外補上 WM_POINTERACTIVATE 回應（觸控啟動訊息與滑鼠不同，舊版沒處理）、關閉按壓長按手勢延遲、選擇模式下 InkCanvas 不再攔截觸控。
- 工具列與畫筆選單按鈕改在 PreviewMouseLeftButtonDown / PreviewTouchDown 就直接觸發，滑鼠與觸控點擊不再依賴 NOACTIVATE 視窗的 Button Click 路徑。
- 切換滑鼠穿透時補上 SetWindowPos FRAMECHANGED，讓 WS_EX_TRANSPARENT 即時生效。
- 修復白板狀態殘留：新放映開始、本次隱藏時都會關閉白板，不再出現全白畫面＋選擇工具卻不能畫也不能點 PPT；手掌擦除若漏掉 TouchUp 也不再卡住工具狀態。

## v1.2.2 修復
- 修復畫筆選單開著時，點橡皮／白板等其他按鈕第一下沒反應（只關掉選單、要點第二下）：選單改為 StaysOpen，不再攔截下一個點擊；改由程式明確關閉選單（點其他工具列按鈕、開始在投影片上畫記、隱藏／離開時）。
