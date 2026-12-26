using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace LOMChat;

// 언어별 게임 자료 해석 계층(0.53.0 — 요구 2-4: 각 언어는 그 언어의 프롬프트·대사를 써야 하고 섞이면 안 됨).
//   · ko           → 팩에서 뽑은 현행 텍스트(story/lines, world/text.txt)를 그대로 쓰므로 null(호출 측 원문 유지).
//   · zhCN / zhTW  → 같은 팩의 lean/lean_ChineseSimplified.txt · lean_ChineseTraditional.txt (키<TAB>본문).
//                    게임이 실제로 쓰는 언어 테이블이라 Character/<id>, Story/<key>, LegendInfo/<key>, CharacterIntro0..4/<id> 모두 존재.
//   · ja           → JPMOD(LOM-JPMOD)가 게임에 주입한 런타임 언어 테이블을 GameProgress.TableText로 읽는다.
//                    모드가 켜진 게임만 일본어를 반환하므로, 시그니처 키의 결과에 가나(かな)가 있으면 일본어 활성으로 판정한다.
//                    활성이 아니면 간체 자료를 쓰고 한 번만 경고한다(Stringtable.bin은 암호화라 파일에서 직접 못 읽음 — 2026-11-19 실측).
// 스레드: 사전 로드는 lock. ja 런타임 조회는 메인 스레드 권장이지만 순수 데이터 조회라 워커에서도 try/catch로 견디고, 실패 시 간체로 폴백한다.
internal static class TextSource
{
	private static readonly object Gate = new object();

	private static string _packRoot;

	// 언어 인덱스(Lang.ZhCn/Lang.ZhTw) → 키 사전. 쓴 언어만 늦게 채운다.
	private static readonly Dictionary<string, string>[] Tables = new Dictionary<string, string>[4];

	private static bool _jaProbed;

	private static bool _jaWorks;

	private static bool _jaWarned;

	private static readonly Dictionary<string, string> JaCache = new Dictionary<string, string>(StringComparer.Ordinal);

	// 경고/진단 출력 연결(ChatPlugin).
	internal static Action<string> Log;

	internal static void Configure(string packRoot)
	{
		lock (Gate)
		{
			if (_packRoot != packRoot)
			{
				_packRoot = packRoot;
				Tables[Lang.ZhCn] = null;
				Tables[Lang.ZhTw] = null;
			}
		}
	}

	// 현재 언어에서 키(예: "Character/girl2", "Story/N_Act_1_001", "LegendInfo/Ch_0_4_1_001")에 해당하는 본문을 돌려 준다.
	// 없으면 null — 호출 측이 원문(한국어)을 유지할지 줄 자체를 버릴지 정한다. 한국어 모드는 항상 null(원문이 곧 정답).
	internal static string Get(string key)
	{
		if (string.IsNullOrEmpty(key))
		{
			return null;
		}
		switch (Lang.Cur)
		{
		case Lang.Ko:
			return null;
		case Lang.Ja:
			return GetJa(key);
		default:
			return GetTable(Lang.Cur, key);
		}
	}

	// 인물 이름 — 대사 근거 실명(NameBook.RealNames)이 최우선, 다음은 각 언어 테이블의 Character/<id>.
	//   없으면 폴백(보통 팩의 한국어 이름).
	internal static string CharacterName(string id, string fallback)
	{
		if (string.IsNullOrEmpty(id))
		{
			return fallback;
		}
		string real = NameBook.RealName(id, LangKey(Lang.Cur));
		if (!string.IsNullOrEmpty(real))
		{
			return real;
		}
		string t = Get("Character/" + id);
		if (!string.IsNullOrEmpty(t) && !HasHangul(t))
		{
			return t;
		}
		string tryId = id;
		while (!string.IsNullOrEmpty(tryId))
		{
			string nb = NameBook.Name(tryId, LangKey(Lang.Cur), null);
			if (!string.IsNullOrEmpty(nb) && !HasHangul(nb))
			{
				return nb;
			}
			int us = tryId.LastIndexOf('_');
			if (us <= 0)
			{
				break;
			}
			string suffix = tryId.Substring(us + 1);
			if (suffix.Length == 0 || !suffix.All((char c) => char.IsLetterOrDigit(c)))
			{
				break;
			}
			tryId = tryId.Substring(0, us);
		}
		return fallback;
	}

	internal static string LangKey(int lang)
	{
		if (lang == Lang.ZhCn)
		{
			return "zh_cn";
		}
		if (lang == Lang.ZhTw)
		{
			return "zh_tw";
		}
		if (lang == Lang.Ja)
		{
			return "ja";
		}
		return "ko";
	}

	// 즉시 현재 언어의 자료를 올려 테이블 크기를 돌려 준다(진단용 — 0.53.2). 한국어=-1, 일본어 활성=1, 실패=0.
	internal static int WarmUp()
	{
		switch (Lang.Cur)
		{
		case Lang.Ko:
			return -1;
		case Lang.Ja:
			return ProbeJa() ? 1 : 0;
		default:
			Dictionary<string, string> table = Ensure(Lang.Cur);
			return (table != null) ? table.Count : 0;
		}
	}

	internal static bool HasHangul(string s)
	{
		if (string.IsNullOrEmpty(s))
		{
			return false;
		}
		for (int i = 0; i < s.Length; i++)
		{
			char c = s[i];
			if ((c >= '가' && c <= '힣') || (c >= '㄰' && c <= '㆏'))
			{
				return true;
			}
		}
		return false;
	}

	private static string GetTable(int lang, string key)
	{
		Dictionary<string, string> table = Ensure(lang);
		if (table == null)
		{
			return null;
		}
		string value;
		return table.TryGetValue(key, out value) ? value : null;
	}

	private static string GetJa(string key)
	{
		if (!ProbeJa())
		{
			return GetTable(Lang.ZhCn, key);
		}
		string cached;
		lock (Gate)
		{
			if (JaCache.TryGetValue(key, out cached))
			{
				return (cached.Length > 0) ? cached : null;
			}
		}
		string text = null;
		try
		{
			text = GameProgress.TableText(key);
		}
		catch (Exception)
		{
			text = null;
		}
		// 0.53.4 — 게임 런테이블이 클라이언트 언어(한글)를 섞어 주면 그 값은 버리고 간체 자료로 대체한다(비한국어에 한글 혼입 금지).
		if (string.IsNullOrEmpty(text) || HasHangul(text))
		{
			return GetTable(Lang.ZhCn, key);
		}
		lock (Gate)
		{
			JaCache[key] = text;
		}
		return text;
	}

	// 일본어 활성 판정 — 게임 첫 대사 키를 시그니처로 써서 결과가 가나를 포함하면 JPMOD가 살아 있는 것으로 본다.
	// (순수 한자 문자열과 구별되게, 문장이 길어 가나가 반드시 들어가는 키를 고른다.)
	private static bool ProbeJa()
	{
		lock (Gate)
		{
			if (_jaProbed)
			{
				return _jaWorks;
			}
			string[] probes = new string[2] { "Story/N_Act_1_003", "CombatTalking/1814_01_06_002" };
			for (int i = 0; i < probes.Length; i++)
			{
				string v = null;
				try
				{
					v = GameProgress.TableText(probes[i]);
				}
				catch (Exception)
				{
					v = null;
				}
				if (!string.IsNullOrEmpty(v) && HasKana(v))
				{
					_jaProbed = true;
					_jaWorks = true;
					Log?.Invoke("[언어] 일본어 모드 활성 — JPMOD 런타임 테이블 사용");
					return true;
				}
			}
			// 재시도 허용: 게임이 아직 부팅 중이면 다음에 다시probe한다(처음 성공할 때까지 probed 상태를 올리지 않음).
			if (!_jaWarned)
			{
				_jaWarned = true;
				Log?.Invoke("[언어] 일본어 모드를 켰지만 게임이 일본어로 실행 중이 아닙니다 — JPMOD(LOM-JPMOD) 설치 후 게임 언어를 日本語로 설정하세요. 그동안 중국본(간체) 자료를 사용합니다");
			}
			return false;
		}
	}

	private static bool HasKana(string s)
	{
		for (int i = 0; i < s.Length; i++)
		{
			char c = s[i];
			if (c >= 'ぁ' && c <= 'ヿ')
			{
				return true;
			}
		}
		return false;
	}

	private static Dictionary<string, string> Ensure(int lang)
	{
		Dictionary<string, string> table = Tables[lang];
		if (table != null)
		{
			return table;
		}
		lock (Gate)
		{
			table = Tables[lang];
			if (table != null)
			{
				return table;
			}
			string file = Lang.PackFile(lang);
			if (string.IsNullOrEmpty(file) || string.IsNullOrEmpty(_packRoot))
			{
				return null;
			}
			string path = Path.Combine(Path.Combine(_packRoot, "lean"), file);
			Dictionary<string, string> loaded = new Dictionary<string, string>(StringComparer.Ordinal);
			int count = 0;
			try
			{
				if (File.Exists(path))
				{
					using StreamReader reader = new StreamReader(path, Encoding.UTF8);
					string line;
					while ((line = reader.ReadLine()) != null)
					{
						if (line.Length == 0 || line[0] == '#')
						{
							continue;
						}
						int tab = line.IndexOf('\t');
						if (tab <= 0)
						{
							continue;
						}
						string key = line.Substring(0, tab);
						if (!loaded.ContainsKey(key))
						{
							loaded[key] = line.Substring(tab + 1);
							count++;
						}
					}
				}
			}
			catch (Exception ex)
			{
				Log?.Invoke("[언어] 자료 테이블 읽기 실패(" + file + "): " + ex.Message);
			}
			if (count == 0)
			{
				Log?.Invoke("[언어] 자료 테이블이 비었거나 없습니다: " + path + " — LOMExtract 팩의 lean 폴더를 확인하세요");
				return null;
			}
			Log?.Invoke("[언어] 자료 테이블 로드: " + file + " · " + count + "키");
			Tables[lang] = loaded;
			return loaded;
		}
	}
}
