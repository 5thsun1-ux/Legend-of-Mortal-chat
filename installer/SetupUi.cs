using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Windows.Forms;

namespace LOMChatSetup
{
	internal static class Program
	{
		[STAThread]
		private static void Main(string[] args)
		{
			Application.EnableVisualStyles();
			Application.SetCompatibleTextRenderingDefault(false);
			// 선택: --lang=ko|zh-Hans|zh-Hant|ja|en 로 표시 언어를 강제할 수 있다. 없으면 Windows 표시 언어를 따른다.
			string code = null;
			if (args != null)
			{
				foreach (string a in args)
				{
					if (a != null && a.StartsWith("--lang=", StringComparison.OrdinalIgnoreCase))
					{
						code = a.Substring("--lang=".Length);
					}
				}
			}
			Application.Run(new SetupForm(code));
		}
	}

	internal sealed class Lang
	{
		public string Code;
		public string Name;
		public string FontFamily;
		public string LogFont;
		public Dictionary<string, string> S = new Dictionary<string, string>();

		public string T(string key)
		{
			string v;
			return S.TryGetValue(key, out v) ? v : key;
		}

		public string F(string key, string arg)
		{
			string t = T(key);
			if (t.IndexOf("{0}", StringComparison.Ordinal) < 0) { return t; }
			string r = t.Replace("{0}", arg ?? "");
			if (string.IsNullOrEmpty(arg)) { r = r.TrimEnd(' ', ':', '\uFF1A'); }
			return r;
		}

		public Lang Add(string key, string value) { S[key] = value; return this; }
	}

	// 설치 프로그램 UI 문구: 한국어 · 简体中文 · 繁體中文 · 日本語 · English.
	internal static class Langs
	{
		public static List<Lang> All()
		{
			List<Lang> list = new List<Lang>();
			list.Add(Korean());
			list.Add(Simplified());
			list.Add(Traditional());
			list.Add(Japanese());
			list.Add(English());
			return list;
		}

		// 실행 중인 Windows 표시 언어에 맞춰 기본 언어를 고른다. 그 밖의 언어는 English.
		public static int Detect()
		{
			string name;
			try { name = Thread.CurrentThread.CurrentUICulture.Name; } catch { name = ""; }
			name = (name ?? "").ToLowerInvariant();
			if (name.StartsWith("ko")) { return 0; }
			if (name.StartsWith("ja")) { return 3; }
			if (name.StartsWith("zh"))
			{
				if (name.IndexOf("hant") >= 0 || name.StartsWith("zh-tw") || name.StartsWith("zh-hk") || name.StartsWith("zh-mo")) { return 2; }
				return 1;
			}
			return 4;
		}

		// --lang= 값에 해당하는 언어 순번. 모르는 값이면 -1.
		public static int Find(List<Lang> langs, string code)
		{
			if (string.IsNullOrEmpty(code)) { return -1; }
			string c = code.Trim().ToLowerInvariant();
			if (c == "cn" || c == "chs" || c == "zh-cn") { c = "zh-hans"; }
			else if (c == "tw" || c == "cht" || c == "zh-tw") { c = "zh-hant"; }
			else if (c == "jp") { c = "ja"; }
			else if (c == "kr") { c = "ko"; }
			for (int i = 0; i < langs.Count; i++)
			{
				if (string.Equals(langs[i].Code, c, StringComparison.OrdinalIgnoreCase)) { return i; }
			}
			return -1;
		}

		private static Lang Korean()
		{
			Lang l = new Lang();
			l.Code = "ko"; l.Name = "한국어"; l.FontFamily = "Malgun Gothic"; l.LogFont = "Consolas";
			l.Add("win_title", "LOMChat 자동 설치")
			 .Add("heading", "LOMChat 자동 설치")
			 .Add("sub", "BepInEx(최신 빌드)와 LOMChat(최신 버전)을 자동으로 내려받아 설치합니다.")
			 .Add("lang", "언어")
			 .Add("game_label", "《활협전》 게임 폴더")
			 .Add("browse", "찾아보기...")
			 .Add("status_found", "게임 폴더를 찾았습니다. (Unity {0} · win-{1})")
			 .Add("status_notfound", "게임 폴더를 자동으로 찾지 못했습니다. [찾아보기...]로 직접 선택하세요.")
			 .Add("status_bad", "이 폴더에서 《활협전》(Mortal.exe, Mortal_Data)을 찾을 수 없습니다.")
			 .Add("status_running", "게임이 실행 중입니다. 설치하기 전에 게임을 종료하세요.")
			 .Add("bep_ok", "BepInEx: 설치됨 (그대로 유지)")
			 .Add("bep_no", "BepInEx: 설치 필요 — 최신 빌드를 자동으로 설치합니다")
			 .Add("lom_ok", "LOMChat: {0} 설치됨 — 최신 버전으로 교체합니다")
			 .Add("lom_no", "LOMChat: 설치 필요 — 최신 버전을 자동으로 설치합니다")
			 .Add("hint", "설치 중에는 게임을 실행하지 마세요. 이미 있는 LOMChat DLL은 최신 버전으로 교체됩니다.")
			 .Add("btn_install", "설치 시작")
			 .Add("btn_busy", "설치 중...")
			 .Add("btn_launch", "게임 실행")
			 .Add("btn_close", "닫기")
			 .Add("confirm_close", "설치가 아직 끝나지 않았습니다. 정말 닫을까요?")
			 .Add("folder_dlg", "《활협전》 게임 폴더 선택")
			 .Add("log_ready", "게임 폴더를 확인한 뒤 [설치 시작]을 누르세요.")
			 .Add("log_start", "설치를 시작합니다...")
			 .Add("log_done", "설치 완료: LOMChat {0}. [게임 실행]을 누르거나 게임을 직접 실행하세요.")
			 .Add("log_failed", "설치 실패: {0}")
			 .Add("launch_fail", "게임을 실행하지 못했습니다. Steam에서 직접 실행하세요.")
			 .Add("bepinex_skip", "BepInEx가 이미 설치되어 있어 건너뜁니다.")
			 .Add("bepinex_page_fail", "BepInEx 페이지를 읽지 못해 최근 확인된 빌드를 사용합니다.")
			 .Add("bepinex_download", "BepInEx 내려받는 중: {0}")
			 .Add("bepinex_extract", "BepInEx 압축을 푸는 중...")
			 .Add("bepinex_backup", "기존 BepInEx 파일을 백업했습니다: {0}")
			 .Add("bepinex_done", "BepInEx 설치 완료.")
			 .Add("bepinex_console_off", "BepInEx 콘솔 창을 숨기도록 설정했습니다.")
			 .Add("lomchat_check", "최신 LOMChat 릴리스 확인 중...")
			 .Add("lomchat_download", "LOMChat {0} 내려받는 중...")
			 .Add("lomchat_install", "LOMChat 설치 중: {0}")
			 .Add("lomchat_done", "LOMChat {0} 설치 완료.")
			 .Add("err_NOT_GAME", "게임 폴더가 올바르지 않습니다.")
			 .Add("err_GAME_RUNNING", "게임이 실행 중입니다. 게임을 종료한 뒤 다시 시도하세요.")
			 .Add("err_NO_RELEASE", "GitHub Releases에서 LOMChat 배포판 DLL을 찾지 못했습니다.")
			 .Add("err_ERR_NETWORK", "네트워크 오류: {0}")
			 .Add("err_BEPINEX_FAIL", "BepInEx 설치 실패: {0}")
			 .Add("err_BAD_DLL", "내려받은 LOMChat DLL 파일이 올바르지 않습니다.")
			 .Add("err_INSTALL_FAIL", "파일을 설치하지 못했습니다: {0}")
			 .Add("err_UNKNOWN", "알 수 없는 오류: {0}")
			 .Add("log_open", "오류 로그 열기")
			 .Add("log_copy", "로그 복사")
			 .Add("log_file", "오류 로그 파일: {0}")
			 .Add("log_copied", "로그가 복사됐습니다. 제작자에게 보내주세요.");
			return l;
		}

		private static Lang Simplified()
		{
			Lang l = new Lang();
			l.Code = "zh-hans"; l.Name = "简体中文"; l.FontFamily = "Microsoft YaHei UI"; l.LogFont = "Consolas";
			l.Add("win_title", "LOMChat 自动安装")
			 .Add("heading", "LOMChat 自动安装")
			 .Add("sub", "自动下载并安装 BepInEx（最新构建）和 LOMChat（最新版本）。")
			 .Add("lang", "语言")
			 .Add("game_label", "《活侠传》游戏文件夹")
			 .Add("browse", "浏览...")
			 .Add("status_found", "已找到游戏文件夹。（Unity {0} · win-{1}）")
			 .Add("status_notfound", "未能自动找到游戏文件夹。请用 [浏览...] 手动选择。")
			 .Add("status_bad", "此文件夹中找不到《活侠传》（Mortal.exe、Mortal_Data）。")
			 .Add("status_running", "游戏正在运行。安装前请先关闭游戏。")
			 .Add("bep_ok", "BepInEx：已安装（保持不变）")
			 .Add("bep_no", "BepInEx：未安装 — 将自动安装最新构建")
			 .Add("lom_ok", "LOMChat：已安装 {0} — 将替换为最新版本")
			 .Add("lom_no", "LOMChat：未安装 — 将自动安装最新版本")
			 .Add("hint", "安装期间请勿启动游戏。现有的 LOMChat DLL 会被替换为最新版本。")
			 .Add("btn_install", "开始安装")
			 .Add("btn_busy", "安装中...")
			 .Add("btn_launch", "启动游戏")
			 .Add("btn_close", "关闭")
			 .Add("confirm_close", "安装尚未完成。确定要关闭吗？")
			 .Add("folder_dlg", "选择《活侠传》游戏文件夹")
			 .Add("log_ready", "请确认游戏文件夹，然后点 [开始安装]。")
			 .Add("log_start", "开始安装...")
			 .Add("log_done", "安装完成：LOMChat {0}。请点 [启动游戏] 或直接启动游戏。")
			 .Add("log_failed", "安装失败：{0}")
			 .Add("launch_fail", "无法启动游戏。请从 Steam 启动。")
			 .Add("bepinex_skip", "BepInEx 已安装，跳过。")
			 .Add("bepinex_page_fail", "无法读取 BepInEx 构建页面，改用最近确认的构建。")
			 .Add("bepinex_download", "正在下载 BepInEx：{0}")
			 .Add("bepinex_extract", "正在解压 BepInEx...")
			 .Add("bepinex_backup", "已备份原有 BepInEx 文件：{0}")
			 .Add("bepinex_done", "BepInEx 安装完成。")
			 .Add("bepinex_console_off", "已设置隐藏 BepInEx 控制台窗口。")
			 .Add("lomchat_check", "正在检查最新 LOMChat 发布...")
			 .Add("lomchat_download", "正在下载 LOMChat {0}...")
			 .Add("lomchat_install", "正在安装 LOMChat：{0}")
			 .Add("lomchat_done", "LOMChat {0} 安装完成。")
			 .Add("err_NOT_GAME", "游戏文件夹不正确。")
			 .Add("err_GAME_RUNNING", "游戏正在运行。请关闭游戏后重试。")
			 .Add("err_NO_RELEASE", "在 GitHub Releases 上找不到 LOMChat 发布版 DLL。")
			 .Add("err_ERR_NETWORK", "网络错误：{0}")
			 .Add("err_BEPINEX_FAIL", "BepInEx 安装失败：{0}")
			 .Add("err_BAD_DLL", "下载的 LOMChat DLL 文件不正确。")
			 .Add("err_INSTALL_FAIL", "无法安装文件：{0}")
			 .Add("err_UNKNOWN", "未知错误：{0}")
			 .Add("log_open", "打开错误日志")
			 .Add("log_copy", "复制日志")
			 .Add("log_file", "错误日志文件：{0}")
			 .Add("log_copied", "日志已复制。请发送给制作者。");
			return l;
		}

		private static Lang Traditional()
		{
			Lang l = new Lang();
			l.Code = "zh-hant"; l.Name = "繁體中文"; l.FontFamily = "Microsoft JhengHei UI"; l.LogFont = "Consolas";
			l.Add("win_title", "LOMChat 自動安裝")
			 .Add("heading", "LOMChat 自動安裝")
			 .Add("sub", "自動下載並安裝 BepInEx（最新組建）和 LOMChat（最新版本）。")
			 .Add("lang", "語言")
			 .Add("game_label", "《活俠傳》遊戲資料夾")
			 .Add("browse", "瀏覽...")
			 .Add("status_found", "已找到遊戲資料夾。（Unity {0} · win-{1}）")
			 .Add("status_notfound", "未能自動找到遊戲資料夾。請用 [瀏覽...] 手動選擇。")
			 .Add("status_bad", "此資料夾中找不到《活俠傳》（Mortal.exe、Mortal_Data）。")
			 .Add("status_running", "遊戲正在執行。安裝前請先關閉遊戲。")
			 .Add("bep_ok", "BepInEx：已安裝（保持不變）")
			 .Add("bep_no", "BepInEx：未安裝 — 將自動安裝最新組建")
			 .Add("lom_ok", "LOMChat：已安裝 {0} — 將替換為最新版本")
			 .Add("lom_no", "LOMChat：未安裝 — 將自動安裝最新版本")
			 .Add("hint", "安裝期間請勿啟動遊戲。現有的 LOMChat DLL 會被替換為最新版本。")
			 .Add("btn_install", "開始安裝")
			 .Add("btn_busy", "安裝中...")
			 .Add("btn_launch", "啟動遊戲")
			 .Add("btn_close", "關閉")
			 .Add("confirm_close", "安裝尚未完成。確定要關閉嗎？")
			 .Add("folder_dlg", "選擇《活俠傳》遊戲資料夾")
			 .Add("log_ready", "請確認遊戲資料夾，然後點 [開始安裝]。")
			 .Add("log_start", "開始安裝...")
			 .Add("log_done", "安裝完成：LOMChat {0}。請點 [啟動遊戲] 或直接啟動遊戲。")
			 .Add("log_failed", "安裝失敗：{0}")
			 .Add("launch_fail", "無法啟動遊戲。請從 Steam 啟動。")
			 .Add("bepinex_skip", "BepInEx 已安裝，略過。")
			 .Add("bepinex_page_fail", "無法讀取 BepInEx 組建頁面，改用最近確認的組建。")
			 .Add("bepinex_download", "正在下載 BepInEx：{0}")
			 .Add("bepinex_extract", "正在解壓縮 BepInEx...")
			 .Add("bepinex_backup", "已備份原有 BepInEx 檔案：{0}")
			 .Add("bepinex_done", "BepInEx 安裝完成。")
			 .Add("bepinex_console_off", "已設定隱藏 BepInEx 控制台視窗。")
			 .Add("lomchat_check", "正在檢查最新 LOMChat 發佈...")
			 .Add("lomchat_download", "正在下載 LOMChat {0}...")
			 .Add("lomchat_install", "正在安裝 LOMChat：{0}")
			 .Add("lomchat_done", "LOMChat {0} 安裝完成。")
			 .Add("err_NOT_GAME", "遊戲資料夾不正確。")
			 .Add("err_GAME_RUNNING", "遊戲正在執行。請關閉遊戲後重試。")
			 .Add("err_NO_RELEASE", "在 GitHub Releases 上找不到 LOMChat 發佈版 DLL。")
			 .Add("err_ERR_NETWORK", "網路錯誤：{0}")
			 .Add("err_BEPINEX_FAIL", "BepInEx 安裝失敗：{0}")
			 .Add("err_BAD_DLL", "下載的 LOMChat DLL 檔案不正確。")
			 .Add("err_INSTALL_FAIL", "無法安裝檔案：{0}")
			 .Add("err_UNKNOWN", "未知錯誤：{0}")
			 .Add("log_open", "打開錯誤日誌")
			 .Add("log_copy", "複製日誌")
			 .Add("log_file", "錯誤日誌檔案：{0}")
			 .Add("log_copied", "日誌已複製。請傳送給製作者。");
			return l;
		}

		private static Lang Japanese()
		{
			Lang l = new Lang();
			l.Code = "ja"; l.Name = "日本語"; l.FontFamily = "Yu Gothic UI"; l.LogFont = "Consolas";
			l.Add("win_title", "LOMChat 自動インストール")
			 .Add("heading", "LOMChat 自動インストール")
			 .Add("sub", "BepInEx（最新ビルド）と LOMChat（最新バージョン）を自動でダウンロードしてインストールする。")
			 .Add("lang", "言語")
			 .Add("game_label", "『活俠傳』ゲームフォルダ")
			 .Add("browse", "参照...")
			 .Add("status_found", "ゲームフォルダを見つけた。（Unity {0} · win-{1}）")
			 .Add("status_notfound", "ゲームフォルダを自動で見つけられなかった。[参照...] で選ぶ。")
			 .Add("status_bad", "このフォルダに『活俠傳』（Mortal.exe、Mortal_Data）はない。")
			 .Add("status_running", "ゲームが実行中です。インストール前に終了する。")
			 .Add("bep_ok", "BepInEx：インストール済み（そのまま）")
			 .Add("bep_no", "BepInEx：未インストール — 最新ビルドを自動でインストールする")
			 .Add("lom_ok", "LOMChat：{0} インストール済み — 最新版に置き換える")
			 .Add("lom_no", "LOMChat：未インストール — 最新版を自動でインストールする")
			 .Add("hint", "インストール中はゲームを起動しないこと。既存の LOMChat DLL は最新版に置き換わる。")
			 .Add("btn_install", "インストール開始")
			 .Add("btn_busy", "インストール中...")
			 .Add("btn_launch", "ゲーム起動")
			 .Add("btn_close", "閉じる")
			 .Add("confirm_close", "インストールが終わっていない。閉じてもよい？")
			 .Add("folder_dlg", "『活俠傳』ゲームフォルダの選択")
			 .Add("log_ready", "ゲームフォルダを確認して [インストール開始] を押す。")
			 .Add("log_start", "インストールを開始...")
			 .Add("log_done", "完了：LOMChat {0}。 [ゲーム起動] を押すか、ゲームを直接起動する。")
			 .Add("log_failed", "インストール失敗：{0}")
			 .Add("launch_fail", "ゲームを起動できなかった。Steam から起動する。")
			 .Add("bepinex_skip", "BepInEx はインストール済みのため省略。")
			 .Add("bepinex_page_fail", "BepInEx ページを読めなかったため、最後に確認したビルドを使う。")
			 .Add("bepinex_download", "BepInEx をダウンロード中：{0}")
			 .Add("bepinex_extract", "BepInEx を展開中...")
			 .Add("bepinex_backup", "既存の BepInEx ファイルをバックアップした：{0}")
			 .Add("bepinex_done", "BepInEx のインストール完了。")
			 .Add("bepinex_console_off", "BepInEx のコンソールウィンドウを非表示に設定した。")
			 .Add("lomchat_check", "最新の LOMChat リリースを確認中...")
			 .Add("lomchat_download", "LOMChat {0} をダウンロード中...")
			 .Add("lomchat_install", "LOMChat をインストール中：{0}")
			 .Add("lomchat_done", "LOMChat {0} のインストール完了。")
			 .Add("err_NOT_GAME", "ゲームフォルダが正しくない。")
			 .Add("err_GAME_RUNNING", "ゲームが実行中です。終了してからもう一度。")
			 .Add("err_NO_RELEASE", "GitHub Releases に LOMChat の配布 DLL が見つからない。")
			 .Add("err_ERR_NETWORK", "ネットワークエラー：{0}")
			 .Add("err_BEPINEX_FAIL", "BepInEx のインストール失敗：{0}")
			 .Add("err_BAD_DLL", "ダウンロードした LOMChat DLL が正しくない。")
			 .Add("err_INSTALL_FAIL", "ファイルをインストールできなかった：{0}")
			 .Add("err_UNKNOWN", "不明なエラー：{0}")
			 .Add("log_open", "エラーログを開く")
			 .Add("log_copy", "ログをコピー")
			 .Add("log_file", "エラーログファイル：{0}")
			 .Add("log_copied", "ログをコピーしました。製作者へ送ってください。");
			return l;
		}

		private static Lang English()
		{
			Lang l = new Lang();
			l.Code = "en"; l.Name = "English"; l.FontFamily = "Segoe UI"; l.LogFont = "Consolas";
			l.Add("win_title", "LOMChat Setup")
			 .Add("heading", "LOMChat Setup")
			 .Add("sub", "Downloads and installs BepInEx (latest build) and LOMChat (latest version) automatically.")
			 .Add("lang", "Language")
			 .Add("game_label", "Legend of Mortal game folder")
			 .Add("browse", "Browse...")
			 .Add("status_found", "Game folder found. (Unity {0} · win-{1})")
			 .Add("status_notfound", "Game folder not found automatically. Choose it with [Browse...].")
			 .Add("status_bad", "Legend of Mortal (Mortal.exe, Mortal_Data) was not found in this folder.")
			 .Add("status_running", "The game is running. Close it before installing.")
			 .Add("bep_ok", "BepInEx: installed (kept as is)")
			 .Add("bep_no", "BepInEx: not installed — the latest build will be installed automatically")
			 .Add("lom_ok", "LOMChat: {0} installed — it will be replaced with the latest version")
			 .Add("lom_no", "LOMChat: not installed — the latest version will be installed automatically")
			 .Add("hint", "Do not start the game while installing. Any existing LOMChat DLL is replaced with the latest version.")
			 .Add("btn_install", "Install")
			 .Add("btn_busy", "Installing...")
			 .Add("btn_launch", "Launch Game")
			 .Add("btn_close", "Close")
			 .Add("confirm_close", "Installation is not finished yet. Close anyway?")
			 .Add("folder_dlg", "Select the Legend of Mortal game folder")
			 .Add("log_ready", "Check the game folder, then press [Install].")
			 .Add("log_start", "Starting installation...")
			 .Add("log_done", "Done: LOMChat {0} installed. Press [Launch Game] or start the game.")
			 .Add("log_failed", "Installation failed: {0}")
			 .Add("launch_fail", "Could not launch the game. Start it from Steam.")
			 .Add("bepinex_skip", "BepInEx is already installed; skipping.")
			 .Add("bepinex_page_fail", "Could not read the BepInEx builds page; using the last known build.")
			 .Add("bepinex_download", "Downloading BepInEx: {0}")
			 .Add("bepinex_extract", "Extracting BepInEx...")
			 .Add("bepinex_backup", "Backed up existing BepInEx files: {0}")
			 .Add("bepinex_done", "BepInEx installed.")
			 .Add("bepinex_console_off", "Configured BepInEx to hide its console window.")
			 .Add("lomchat_check", "Checking the latest LOMChat release...")
			 .Add("lomchat_download", "Downloading LOMChat {0}...")
			 .Add("lomchat_install", "Installing LOMChat: {0}")
			 .Add("lomchat_done", "LOMChat {0} installed.")
			 .Add("err_NOT_GAME", "The game folder is not valid.")
			 .Add("err_GAME_RUNNING", "The game is running. Close it and try again.")
			 .Add("err_NO_RELEASE", "No LOMChat release DLL was found on GitHub Releases.")
			 .Add("err_ERR_NETWORK", "Network error: {0}")
			 .Add("err_BEPINEX_FAIL", "BepInEx installation failed: {0}")
			 .Add("err_BAD_DLL", "The downloaded LOMChat DLL is not valid.")
			 .Add("err_INSTALL_FAIL", "Could not install files: {0}")
			 .Add("err_UNKNOWN", "Unknown error: {0}")
			 .Add("log_open", "Open Error Log")
			 .Add("log_copy", "Copy Log")
			 .Add("log_file", "Error log file: {0}")
			 .Add("log_copied", "Log copied. Please send it to the author.");
			return l;
		}
	}

	internal sealed class SetupForm : Form
	{
		private static readonly Color ColorAccent = Color.FromArgb(47, 111, 235);
		private static readonly Color ColorOk = Color.FromArgb(21, 128, 61);
		private static readonly Color ColorWarn = Color.FromArgb(161, 98, 7);
		private static readonly Color ColorBad = Color.FromArgb(185, 28, 28);
		private static readonly Color ColorMuted = Color.FromArgb(100, 116, 139);
		private static readonly Color ColorText = Color.FromArgb(30, 41, 59);

		private readonly List<Lang> _langs;
		private int _langIndex;
		private Font _baseFont, _headFont, _logFont, _boldFont;

		private Label _lblHead, _lblLang, _lblSub, _lblGame, _lblStatus, _lblBep, _lblLom, _lblHint, _lblStep;
		private ComboBox _langBox;
		private TextBox _txtDir, _txtLog;
		private Button _btnBrowse, _btnPrimary, _btnClose, _btnLogOpen, _btnLogCopy;

		// 오류 로그 파일: 설치 exe 옆 LOMChat_Setup.log(제작자에게 보낼 수 있게 항상 남긴다).
		private static string SetupLogPath()
		{
			try { return Path.Combine(Path.GetDirectoryName(Application.ExecutablePath), "LOMChat_Setup.log"); }
			catch { return Path.Combine(Path.GetTempPath(), "LOMChat_Setup.log"); }
		}

		private void WriteSetupLog(string line)
		{
			try
			{
				File.AppendAllText(SetupLogPath(), DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + line + Environment.NewLine, new System.Text.UTF8Encoding(false));
			}
			catch
			{
			}
		}
		private ProgressBar _bar;

		private string _state = "idle"; // idle | installing | done
		private bool _ready;
		private string _stepKey = "log_ready";
		private string _stepArg;
		private bool _stepError;
		private GameInfo _game;

		public SetupForm(string langCode = null)
		{
			_langs = Langs.All();
			_langIndex = Langs.Find(_langs, langCode);
			if (_langIndex < 0) { _langIndex = Langs.Detect(); }
			BuildControls();
			ApplyLanguage();
			_ready = true;
		}

		private void BuildControls()
		{
			SuspendLayout();
			AutoScaleMode = AutoScaleMode.Dpi;
			Text = "LOMChat Setup";
			ClientSize = new Size(644, 544);
			FormBorderStyle = FormBorderStyle.FixedSingle;
			MaximizeBox = false;
			StartPosition = FormStartPosition.CenterScreen;
			BackColor = Color.White;
			KeyPreview = true;

			_lblHead = new Label();
			_lblHead.AutoSize = true;
			_lblHead.Location = new Point(20, 16);
			_lblHead.ForeColor = ColorText;

			_lblLang = new Label();
			_lblLang.AutoSize = true;
			_lblLang.Anchor = AnchorStyles.Top | AnchorStyles.Right;

			_langBox = new ComboBox();
			_langBox.DropDownStyle = ComboBoxStyle.DropDownList;
			_langBox.Width = 112;
			_langBox.Anchor = AnchorStyles.Top | AnchorStyles.Right;
			foreach (Lang l in _langs) { _langBox.Items.Add(l.Name); }
			_langBox.SelectedIndex = _langIndex;
			_langBox.SelectedIndexChanged += delegate
			{
				if (!_ready) { return; }
				if (_langBox.SelectedIndex >= 0 && _langBox.SelectedIndex != _langIndex)
				{
					_langIndex = _langBox.SelectedIndex;
					ApplyLanguage();
				}
			};

			_lblSub = new Label();
			_lblSub.AutoSize = false;
			_lblSub.Location = new Point(20, 58);
			_lblSub.Size = new Size(604, 38);
			_lblSub.ForeColor = ColorMuted;

			_lblGame = new Label();
			_lblGame.AutoSize = true;
			_lblGame.Location = new Point(20, 104);
			_lblGame.ForeColor = ColorText;

			_txtDir = new TextBox();
			_txtDir.ReadOnly = true;
			_txtDir.Location = new Point(20, 128);
			_txtDir.Size = new Size(504, 24);
			_txtDir.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
			_txtDir.BackColor = Color.FromArgb(248, 250, 252);
			_txtDir.ForeColor = ColorText;
			_txtDir.TabStop = false;

			_btnBrowse = new Button();
			_btnBrowse.Location = new Point(532, 126);
			_btnBrowse.Size = new Size(92, 28);
			_btnBrowse.Anchor = AnchorStyles.Top | AnchorStyles.Right;
			_btnBrowse.UseVisualStyleBackColor = true;
			_btnBrowse.Click += delegate { BrowseFolder(); };

			_lblStatus = new Label();
			_lblStatus.AutoSize = false;
			_lblStatus.Location = new Point(20, 162);
			_lblStatus.Size = new Size(604, 20);
			_lblStatus.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
			_lblStatus.AutoEllipsis = true;

			_lblBep = new Label();
			_lblBep.AutoSize = false;
			_lblBep.Location = new Point(20, 190);
			_lblBep.Size = new Size(604, 20);
			_lblBep.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
			_lblBep.AutoEllipsis = true;

			_lblLom = new Label();
			_lblLom.AutoSize = false;
			_lblLom.Location = new Point(20, 212);
			_lblLom.Size = new Size(604, 20);
			_lblLom.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
			_lblLom.AutoEllipsis = true;

			_lblHint = new Label();
			_lblHint.AutoSize = false;
			_lblHint.Location = new Point(20, 244);
			_lblHint.Size = new Size(604, 20);
			_lblHint.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
			_lblHint.ForeColor = ColorMuted;
			_lblHint.AutoEllipsis = true;

			_bar = new ProgressBar();
			_bar.Location = new Point(20, 276);
			_bar.Size = new Size(604, 16);
			_bar.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
			_bar.Style = ProgressBarStyle.Continuous;

			_lblStep = new Label();
			_lblStep.AutoSize = false;
			_lblStep.Location = new Point(20, 300);
			_lblStep.Size = new Size(604, 20);
			_lblStep.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
			_lblStep.AutoEllipsis = true;
			_lblStep.ForeColor = ColorText;

			_txtLog = new TextBox();
			_txtLog.Multiline = true;
			_txtLog.ReadOnly = true;
			_txtLog.ScrollBars = ScrollBars.Vertical;
			_txtLog.WordWrap = true;
			_txtLog.Location = new Point(20, 326);
			_txtLog.Size = new Size(604, 144);
			_txtLog.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
			_txtLog.BackColor = Color.FromArgb(248, 250, 252);
			_txtLog.ForeColor = ColorText;
			_txtLog.TabStop = false;

			_btnPrimary = new Button();
			_btnPrimary.Location = new Point(392, 490);
			_btnPrimary.Size = new Size(148, 34);
			_btnPrimary.Anchor = AnchorStyles.Bottom | AnchorStyles.Right;
			_btnPrimary.FlatStyle = FlatStyle.Flat;
			_btnPrimary.FlatAppearance.BorderSize = 0;
			_btnPrimary.BackColor = ColorAccent;
			_btnPrimary.ForeColor = Color.White;
			_btnPrimary.UseVisualStyleBackColor = false;
			_btnPrimary.Click += delegate { PrimaryClick(); };

			_btnClose = new Button();
			_btnClose.Location = new Point(548, 490);
			_btnClose.Size = new Size(76, 34);
			_btnClose.Anchor = AnchorStyles.Bottom | AnchorStyles.Right;
			_btnClose.UseVisualStyleBackColor = true;
			_btnClose.Click += delegate { Close(); };

			_btnLogOpen = new Button();
			_btnLogOpen.Location = new Point(20, 490);
			_btnLogOpen.Size = new Size(128, 34);
			_btnLogOpen.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;
			_btnLogOpen.UseVisualStyleBackColor = true;
			_btnLogOpen.Click += delegate { OpenSetupLog(); };

			_btnLogCopy = new Button();
			_btnLogCopy.Location = new Point(156, 490);
			_btnLogCopy.Size = new Size(112, 34);
			_btnLogCopy.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;
			_btnLogCopy.UseVisualStyleBackColor = true;
			_btnLogCopy.Click += delegate { CopySetupLog(); };

			Controls.AddRange(new Control[] { _lblHead, _lblLang, _langBox, _lblSub, _lblGame, _txtDir, _btnBrowse, _lblStatus, _lblBep, _lblLom, _lblHint, _bar, _lblStep, _txtLog, _btnPrimary, _btnClose, _btnLogOpen, _btnLogCopy });
			ResumeLayout(false);
		}

		protected override void OnShown(EventArgs e)
		{
			base.OnShown(e);
			string found = "";
			try { found = SetupCore.FindGameDir(); } catch { }
			if (!string.IsNullOrEmpty(found))
			{
				_txtDir.Text = found;
			}
			WriteSetupLog("=== LOMChat Setup started ===");
			try
			{
				string ver = System.Reflection.Assembly.GetExecutingAssembly().GetName().Version.ToString();
				WriteSetupLog("installer version: " + ver + " · OS: " + Environment.OSVersion + " · .NET: " + Environment.Version);
				WriteSetupLog("game dir found: " + (string.IsNullOrEmpty(found) ? "(none)" : found));
			}
			catch
			{
			}
			RefreshStatus();
			UpdateStepLabel();
		}

		protected override void OnFormClosing(FormClosingEventArgs e)
		{
			if (_state == "installing" && e.CloseReason == CloseReason.UserClosing)
			{
				Lang l = _langs[_langIndex];
				DialogResult r = MessageBox.Show(this, l.T("confirm_close"), l.T("win_title"), MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2);
				if (r != DialogResult.Yes) { e.Cancel = true; return; }
			}
			base.OnFormClosing(e);
		}

		protected override void Dispose(bool disposing)
		{
			if (disposing)
			{
				DisposeFonts();
			}
			base.Dispose(disposing);
		}

		private void DisposeFonts()
		{
			Font[] old = new Font[] { _baseFont, _headFont, _logFont, _boldFont };
			_baseFont = _headFont = _logFont = _boldFont = null;
			foreach (Font f in old)
			{
				if (f != null) { try { f.Dispose(); } catch { } }
			}
		}

		private void ApplyLanguage()
		{
			Lang l = _langs[_langIndex];
			DisposeFonts();
			_baseFont = new Font(l.FontFamily, 9.5f);
			_headFont = new Font(l.FontFamily, 16f, FontStyle.Bold);
			_boldFont = new Font(l.FontFamily, 9.5f, FontStyle.Bold);
			_logFont = new Font(l.LogFont, 8.5f);
			if (_logFont.Name != l.LogFont) { _logFont = new Font("Courier New", 8.5f); }

			Font = _baseFont;
			_lblHead.Font = _headFont;
			_lblHead.Text = l.T("heading");
			_lblLang.Text = l.T("lang");
			_langBox.Location = new Point(ClientSize.Width - 20 - _langBox.Width, 22);
			Size langSize = TextRenderer.MeasureText(_lblLang.Text, _baseFont);
			_lblLang.Location = new Point(_langBox.Left - langSize.Width - 6, 26);
			_lblSub.Text = l.T("sub");
			_lblGame.Text = l.T("game_label");
			_btnBrowse.Text = l.T("browse");
			_lblHint.Text = l.T("hint");
			_txtLog.Font = _logFont;
			_btnPrimary.Font = _boldFont;
			_btnClose.Text = l.T("btn_close");
			_btnLogOpen.Text = l.T("log_open");
			_btnLogCopy.Text = l.T("log_copy");
			if (_state == "installing") { _btnPrimary.Text = l.T("btn_busy"); }
			else if (_state == "done") { _btnPrimary.Text = l.T("btn_launch"); }
			else { _btnPrimary.Text = l.T("btn_install"); }
			RefreshStatus();
			UpdateStepLabel();
		}

		private void UpdateStepLabel()
		{
			Lang l = _langs[_langIndex];
			string text = l.F(_stepKey, _stepArg);
			_lblStep.Text = text;
			_lblStep.ForeColor = _stepError ? ColorBad : (_state == "installing" ? ColorAccent : ColorText);
		}

		private void SetStep(string key, string arg, bool isError)
		{
			_stepKey = key;
			_stepArg = arg;
			_stepError = isError;
			UpdateStepLabel();
		}

		private void AppendLog(string line)
		{
			if (string.IsNullOrEmpty(line)) { return; }
			_txtLog.AppendText(line + Environment.NewLine);
			WriteSetupLog(line);
		}

		private void OpenSetupLog()
		{
			try
			{
				string path = SetupLogPath();
				if (!File.Exists(path)) { WriteSetupLog("--- LOMChat Setup log ---"); }
				Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
			}
			catch
			{
			}
		}

		private void CopySetupLog()
		{
			try
			{
				string path = SetupLogPath();
				Clipboard.SetText(File.Exists(path) ? File.ReadAllText(path) : _txtLog.Text);
				MessageBox.Show(this, _langs[_langIndex].T("log_copied"), _langs[_langIndex].T("win_title"), MessageBoxButtons.OK, MessageBoxIcon.Information);
			}
			catch
			{
			}
		}

		private static string FindInstalledLomChat(string gameDir)
		{
			try
			{
				string dir = Path.Combine(gameDir, @"BepInEx\plugins");
				if (!Directory.Exists(dir)) { return null; }
				string best = null;
				DateTime bestTime = DateTime.MinValue;
				foreach (string f in Directory.GetFiles(dir, "LOMChat_*.dll"))
				{
					DateTime t = File.GetLastWriteTimeUtc(f);
					if (best == null || t > bestTime) { best = f; bestTime = t; }
				}
				return best == null ? null : Path.GetFileName(best);
			}
			catch
			{
				return null;
			}
		}

		private void RefreshStatus()
		{
			if (_lblStatus == null) { return; }
			Lang l = _langs[_langIndex];
			string dir = (_txtDir.Text ?? "").Trim();
			_game = SetupCore.DetectGame(dir);

			if (dir.Length == 0)
			{
				_lblStatus.Text = l.T("status_notfound");
				_lblStatus.ForeColor = ColorWarn;
			}
			else if (_game == null)
			{
				_lblStatus.Text = l.T("status_bad");
				_lblStatus.ForeColor = ColorBad;
			}
			else if (SetupCore.IsGameRunning(_game))
			{
				_lblStatus.Text = l.T("status_running");
				_lblStatus.ForeColor = ColorWarn;
			}
			else
			{
				_lblStatus.Text = string.Format(l.T("status_found"), _game.Runtime, _game.Arch);
				_lblStatus.ForeColor = ColorOk;
			}

			if (_game == null)
			{
				_lblBep.Visible = false;
				_lblLom.Visible = false;
			}
			else
			{
				_lblBep.Visible = true;
				_lblLom.Visible = true;
				if (SetupCore.IsBepInExInstalled(_game.GameDir))
				{
					_lblBep.Text = l.T("bep_ok");
					_lblBep.ForeColor = ColorOk;
				}
				else
				{
					_lblBep.Text = l.T("bep_no");
					_lblBep.ForeColor = ColorWarn;
				}
				string existing = FindInstalledLomChat(_game.GameDir);
				if (existing != null)
				{
					_lblLom.Text = l.F("lom_ok", existing);
					_lblLom.ForeColor = ColorOk;
				}
				else
				{
					_lblLom.Text = l.T("lom_no");
					_lblLom.ForeColor = ColorWarn;
				}
			}

			bool canInstall = _game != null && _state != "installing";
			_btnPrimary.Enabled = _state == "installing" ? false : (_state == "done" ? true : canInstall);
		}

		private void BrowseFolder()
		{
			Lang l = _langs[_langIndex];
			using (FolderBrowserDialog dlg = new FolderBrowserDialog())
			{
				dlg.Description = l.T("folder_dlg");
				dlg.ShowNewFolderButton = false;
				string cur = (_txtDir.Text ?? "").Trim();
				if (cur.Length > 0 && Directory.Exists(cur)) { dlg.SelectedPath = cur; }
				if (dlg.ShowDialog(this) != DialogResult.OK) { return; }
				_txtDir.Text = dlg.SelectedPath;
				if (_state == "done") { _state = "idle"; _btnPrimary.Text = l.T("btn_install"); _bar.Value = 0; }
				RefreshStatus();
			}
		}

		private void Post(MethodInvoker action)
		{
			if (IsDisposed || Disposing) { return; }
			try { BeginInvoke(action); }
			catch (InvalidOperationException) { } // includes ObjectDisposedException
		}

		private void PrimaryClick()
		{
			if (_state == "installing") { return; }
			if (_state == "done") { LaunchGame(); return; }

			Lang l = _langs[_langIndex];
			RefreshStatus();
			if (_game == null)
			{
				MessageBox.Show(this, l.T("err_NOT_GAME"), l.T("win_title"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
				return;
			}
			if (SetupCore.IsGameRunning(_game))
			{
				RefreshStatus();
				MessageBox.Show(this, l.T("err_GAME_RUNNING"), l.T("win_title"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
				return;
			}

			_state = "installing";
			_txtLog.Clear();
			_bar.Style = ProgressBarStyle.Marquee;
			_bar.MarqueeAnimationSpeed = 30;
			_btnPrimary.Enabled = false;
			_btnPrimary.Text = l.T("btn_busy");
			_btnBrowse.Enabled = false;
			_langBox.Enabled = false;
			SetStep("log_start", null, false);
			AppendLog(l.T("log_start"));

			string dir = _game.GameDir;
			Thread t = new Thread(delegate()
			{
				try
				{
					string ver = SetupCore.Install(
						dir,
						delegate(string key, string arg) { Post(delegate { OnCoreLog(key, arg); }); },
						delegate(int p) { Post(delegate { OnCoreProgress(p); }); });
					Post(delegate { OnInstallDone(ver); });
				}
				catch (SetupException ex)
				{
					string key = ex.Key;
					string arg = ex.Arg;
					string detail = ex.ToString();
					Post(delegate { OnInstallFailed(key, arg, detail); });
				}
				catch (Exception ex)
				{
					string msg = ex.Message;
					string detail = ex.ToString();
					Post(delegate { OnInstallFailed("UNKNOWN", msg, detail); });
				}
			});
			t.IsBackground = true;
			t.Start();
		}

		private void OnCoreLog(string key, string arg)
		{
			Lang l = _langs[_langIndex];
			string text = l.F(key, arg);
			_bar.Style = ProgressBarStyle.Marquee;
			SetStep(key, arg, false);
			AppendLog(text);
		}

		private void OnCoreProgress(int p)
		{
			if (p < 0)
			{
				_bar.Style = ProgressBarStyle.Marquee;
				_bar.MarqueeAnimationSpeed = 30;
			}
			else
			{
				_bar.Style = ProgressBarStyle.Continuous;
				if (p < _bar.Minimum) { p = _bar.Minimum; }
				if (p > _bar.Maximum) { p = _bar.Maximum; }
				_bar.Value = p;
			}
		}

		private void OnInstallDone(string version)
		{
			Lang l = _langs[_langIndex];
			_state = "done";
			_bar.Style = ProgressBarStyle.Continuous;
			_bar.Value = 100;
			_btnPrimary.Text = l.T("btn_launch");
			_btnPrimary.Enabled = true;
			_btnBrowse.Enabled = true;
			_langBox.Enabled = true;
			SetStep("log_done", version, false);
			AppendLog(l.F("log_done", version));
			RefreshStatus();
		}

		private void OnInstallFailed(string key, string arg, string detail)
		{
			Lang l = _langs[_langIndex];
			_state = "idle";
			_bar.Style = ProgressBarStyle.Continuous;
			_bar.Value = 0;
			_btnPrimary.Text = l.T("btn_install");
			_btnPrimary.Enabled = true;
			_btnBrowse.Enabled = true;
			_langBox.Enabled = true;
			// 어떤 오류인지 코드와 함께 표시한다(제작자에게 보낼 때 코드로 바로 찾게).
			string msg = "[" + key + "] " + l.F("err_" + key, arg);
			SetStep("err_" + key, arg, true);
			AppendLog(l.F("log_failed", msg));
			AppendLog(l.F("log_file", SetupLogPath()));
			WriteSetupLog("=== INSTALL FAILED [" + key + "] ===");
			if (!string.IsNullOrEmpty(detail)) { WriteSetupLog(detail); }
			RefreshStatus();
			MessageBox.Show(this, msg + Environment.NewLine + Environment.NewLine + l.F("log_file", SetupLogPath()), l.T("win_title"), MessageBoxButtons.OK, MessageBoxIcon.Error);
		}

		private void LaunchGame()
		{
			Lang l = _langs[_langIndex];
			try
			{
				Process.Start(new ProcessStartInfo("steam://rungameid/" + SetupCore.SteamAppId) { UseShellExecute = true });
				return;
			}
			catch
			{
			}
			try
			{
				if (_game != null)
				{
					Process.Start(new ProcessStartInfo(_game.ExePath) { WorkingDirectory = _game.GameDir, UseShellExecute = true });
					return;
				}
			}
			catch
			{
			}
			MessageBox.Show(this, l.T("launch_fail"), l.T("win_title"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
		}
	}
}
