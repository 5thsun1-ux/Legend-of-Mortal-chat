using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace LOMChat;

// 0.60.0 — «창작 지원» 게임 내부 검색: 본편 대사 전체(dialogue_by_character.txt, ~77천 행)와
// 인물 전기(persona 카드의 intro/title)를 키워드로 전수 스캔해 원문 그대로 돌려준다(읽기 전용 — 팩을 바꾸지 않는다).
// 색인은 팩 로드당 한 번惰性으로 만들고 ReloadPack에서 Invalidate 한다.
// 0.60.3 — 결과는 «화자 · 표정 · 원문»만 보여 준다(키 숨김 — key는 내부 결합열로만 사용).
//          표정은 게임 대본의 key→표정 매핑(LineMoods)에서 채운다.
//          «병렬 언어»(간체/정체)를 켜면 lean 테이블로 같은 문장의 대역을 함께 싣고, 그 언어로도 검색된다.
internal static class GameSearch
{
	internal sealed class Hit
	{
		internal string Kind = "line"; // line=본편 대사 / bio=전기(傳記)
		internal string Who = string.Empty; // 대사 화자 id · 전기 인물 id
		internal string Key = string.Empty; // 내부 결합열(언어 병합·표정 조회). UI에는 띄우지 않는다.
		internal string Script = string.Empty; // 대본 이름 — 표정 조회용
		internal string Mood = string.Empty; // 표정 코드(빈칸 = 대본에 없음)
		internal string TextKo = string.Empty; // 한국어 원문(전기는 전기 본문)
		internal string TextS = string.Empty; // 간체 대역(병렬 언어 켜진 행만 채움)
		internal string TextT = string.Empty; // 정체 대역
		internal string TextJ = string.Empty; // 일본어 대역(0.60.4)
		internal int Score;
	}

	private static string _root = string.Empty;

	private static readonly List<string[]> _lines = new List<string[]>(); // {화자id, key, 본문, 스크립트}

	internal static void Invalidate()
	{
		lock (_lines)
		{
			_lines.Clear();
			_root = string.Empty;
		}
		lock (_pairs)
		{
			_pairs.Clear();
			_pairLang = string.Empty;
		}
		lock (_zhLock)
		{
			_zhRootS = string.Empty;
			_zhRootT = string.Empty;
			_zhRootJ = string.Empty;
			_zhS.Clear();
			_zhT.Clear();
			_zhJ.Clear();
			_moodMap.Clear();
		}
	}

	private static void Ensure(string root)
	{
		root = root ?? string.Empty;
		lock (_lines)
		{
			if (string.Equals(_root, root, StringComparison.OrdinalIgnoreCase) && _lines.Count > 0)
			{
				return;
			}
			_lines.Clear();
			_root = root;
		}
		string path = Path.Combine(root, Path.Combine("story", "dialogue_by_character.txt"));
		if (!File.Exists(path))
		{
			path = Path.Combine(root, Path.Combine("story", "dialogue_by_character.tsv"));
		}
		if (!File.Exists(path))
		{
			return;
		}
		List<string[]> rows = new List<string[]>();
		try
		{
			using StreamReader sr = new StreamReader(path, Encoding.UTF8);
			string l;
			while ((l = sr.ReadLine()) != null)
			{
				if (l.Length == 0 || l[0] == '#')
				{
					continue;
				}
				string[] c = l.Split('\t');
				if (c.Length < 3 || c[2].Length == 0)
				{
					continue;
				}
				rows.Add(new string[4] { c[0], c[1], Unesc(c[2]), ((c.Length > 3) ? c[3] : string.Empty) });
			}
		}
		catch
		{
			return;
		}
		lock (_lines)
		{
			_lines.Clear();
			_lines.AddRange(rows);
			_root = root;
		}
	}

	// ── 0.60.3 병렬 언어 색인 — lean_Chinese{Simplified,Traditional}.tsv (키에서 "Story/"만 벗겨 대사 key와 결합)
	// 0.60.4 — 일본어: 본 설치에는 일본어 문자열이 없다(암호화 볼트). 대신 «형제 설치 트리»(예: …\일본어\)에서
	//          LOMChat이 1회 실행되면 그 트리의 config에 덤프가 떨어지고, 여기서 가나 판자로 찾아 결합한다.
	private static readonly object _zhLock = new object();

	private static readonly Dictionary<string, string> _zhS = new Dictionary<string, string>(StringComparer.Ordinal);

	private static readonly Dictionary<string, string> _zhT = new Dictionary<string, string>(StringComparer.Ordinal);

	private static readonly Dictionary<string, string> _zhJ = new Dictionary<string, string>(StringComparer.Ordinal);

	private static string _zhRootS = string.Empty;

	private static string _zhRootT = string.Empty;

	private static string _zhRootJ = string.Empty;

	private static readonly string[] KnownLean = new string[3] { "Korean", "ChineseSimplified", "ChineseTraditional" };

	// 일본어 테이블 후보: 팩 lean → 형제 설치 트리의 LOMChat/LOMExtract pack lean.
	// 알려진 3개 언어를 제외한 lean_*.tsv 중 가나가 섞인 파일 = 일본어 덤프(이름 형식 무관 — SafeName 결과와 상관없음).
	private static string FindJapanese(string root)
	{
		string p = ScanLeanDir(Path.Combine(root ?? string.Empty, "lean"));
		if (!string.IsNullOrEmpty(p))
		{
			return p;
		}
		try
		{
			string dir = Path.GetFullPath(root ?? string.Empty);
			string gameRoot = null;
			for (int up = 0; up < 6 && dir != null; up++)
			{
				if (string.Equals(new DirectoryInfo(dir).Name, "BepInEx", StringComparison.OrdinalIgnoreCase))
				{
					DirectoryInfo gr = Directory.GetParent(dir);
					gameRoot = (gr != null) ? gr.FullName : null;
					break;
				}
				DirectoryInfo par = Directory.GetParent(dir);
				dir = (par != null) ? par.FullName : null;
			}
			if (gameRoot == null)
			{
				return string.Empty;
			}
			foreach (string sub in Directory.GetDirectories(gameRoot))
			{
				foreach (string cfg in new string[2] { "LOMChat", "LOMExtract" })
				{
					p = ScanLeanDir(Path.Combine(sub, Path.Combine("BepInEx", Path.Combine("config", Path.Combine(cfg, Path.Combine("pack", "lean"))))));
					if (!string.IsNullOrEmpty(p))
					{
						return p;
					}
				}
			}
		}
		catch
		{
		}
		return string.Empty;
	}

	private static string ScanLeanDir(string leanDir)
	{
		try
		{
			if (!Directory.Exists(leanDir))
			{
				return string.Empty;
			}
			// 0.60.8 — 추출기 산출 확장자가 .txt(Pack.Ext)일 수 있다. .tsv/.txt 모두 받는다(알려진 3개 언어 제외 + 가나 판정은 유지).
			string[] pats = new string[2] { "lean_*.tsv", "lean_*.txt" };
			for (int pj = 0; pj < pats.Length; pj++)
			{
				foreach (string f in Directory.GetFiles(leanDir, pats[pj]))
				{
					string stem = Path.GetFileNameWithoutExtension(f);
					if (stem.Length <= 5)
					{
						continue;
					}
					stem = stem.Substring(5); // "lean_" 접두 제거
					bool known = false;
					for (int k = 0; k < KnownLean.Length; k++)
					{
						if (stem.IndexOf(KnownLean[k], StringComparison.OrdinalIgnoreCase) >= 0)
						{
							known = true;
							break;
						}
					}
					if (known || !HasKana(f))
					{
						continue;
					}
					return f;
				}
			}
		}
		catch
		{
		}
		return string.Empty;
	}

	// 가나(히라가나·가타카나 U+3041–U+30FF)가 보이면 일본어 자료로 본다 — 한자뿐인 중어 표와 구별. 코드포인트 판정(리터럴 없음).
	private static bool HasKana(string file)
	{
		try
		{
			using StreamReader sr = new StreamReader(file, Encoding.UTF8);
			char[] buf = new char[4096];
			int n = sr.Read(buf, 0, buf.Length);
			for (int i = 0; i < n; i++)
			{
				int code = buf[i];
				if (code >= 0x3041 && code <= 0x30FF)
				{
					return true;
				}
			}
		}
		catch
		{
		}
		return false;
	}

	internal static bool HasJapanese(string root)
	{
		lock (_zhLock)
		{
			if (_zhJ.Count > 0)
			{
				return true;
			}
		}
		return !string.IsNullOrEmpty(FindJapanese(root));
	}

	// lang: 's'=간체 't'=정체 'j'=일본어
	private static void EnsureLang(string root, char lang)
	{
		root = root ?? string.Empty;
		lock (_zhLock)
		{
			string have = (lang == 't') ? _zhRootT : ((lang == 'j') ? _zhRootJ : _zhRootS);
			if (string.Equals(have, root, StringComparison.OrdinalIgnoreCase))
			{
				return;
			}
			Dictionary<string, string> into = (lang == 't') ? _zhT : ((lang == 'j') ? _zhJ : _zhS);
			into.Clear();
			// 추출기 산출 확장자는 .txt(Pack.Ext) — .tsv만 찾으면 간체·정체가 빈 채로 로드된다(일본어는 FindJapanese가 확장자 둘 다 봄).
			string p = (lang == 'j') ? FindJapanese(root) : Path.Combine(root, Path.Combine("lean", (lang == 't') ? "lean_ChineseTraditional.tsv" : "lean_ChineseSimplified.tsv"));
			if (!File.Exists(p) && lang != 'j')
			{
				p = Path.Combine(root, Path.Combine("lean", (lang == 't') ? "lean_ChineseTraditional.txt" : "lean_ChineseSimplified.txt"));
			}
			if (File.Exists(p))
			{
				try
				{
					using StreamReader sr = new StreamReader(p, Encoding.UTF8);
					string l;
					while ((l = sr.ReadLine()) != null)
					{
						if (l.Length < 9 || l[0] == '#')
						{
							continue;
						}
						int tab = l.IndexOf('\t');
						if (tab <= 7 || l.IndexOf('\t', tab + 1) >= 0 || l.Substring(0, 7) != "Story/D" && l.Substring(0, 7) != "Story/T" && l.Substring(0, 7) != "Story/N")
						{
							continue; // 인물 대사·나레이션 키만 — UI 문자열은 검색 대상 아님
						}
						into[l.Substring(6, tab - 6)] = Unesc(l.Substring(tab + 1)); // "Story/"(6자)만 벗긴다 — 대사 key와 동일 형식
					}
				}
				catch
				{
				}
			}
			// 파일이 없어 빈 채로 로드된 것으로 표시하면 팩이 준비된 뒤에도 재시도하지 않는다 — 로드 성공한 경우에만 표시한다.
			if (File.Exists(p))
			{
				if (lang == 't')
				{
					_zhRootT = root;
				}
				else if (lang == 'j')
				{
					_zhRootJ = root;
				}
				else
				{
					_zhRootS = root;
				}
			}
		}
	}

	// key→표정 매핑은 대본(lua) 단위 캐시 — 채팅의 «지금 감정»과 같은 원본(LineMoods)에서 가져온다.
	private static readonly Dictionary<string, Dictionary<string, string>> _moodMap = new Dictionary<string, Dictionary<string, string>>(StringComparer.Ordinal);

	private static string MoodFor(string root, string script, string key)
	{
		if (string.IsNullOrEmpty(script) || string.IsNullOrEmpty(key))
		{
			return string.Empty;
		}
		lock (_moodMap)
		{
			if (_moodMap.TryGetValue(script, out var m))
			{
				string v0;
				return m.TryGetValue(key, out v0) ? v0 : string.Empty;
			}
			Dictionary<string, string> mm;
			try
			{
				mm = LineMoods.MapForScripts(root, new List<string> { script });
			}
			catch
			{
				mm = new Dictionary<string, string>();
			}
			if (mm == null)
			{
				mm = new Dictionary<string, string>();
			}
			_moodMap[script] = mm;
			string v;
			return mm.TryGetValue(key, out v) ? v : string.Empty;
		}
	}

	// scope: 0=대사만 · 1=전기만 · 2=둘 다. wantS/wantT/wantJ — 병렬 언어: 그 언어로도 검색되고 결과에 함께 실린다.
	// whoFilter: 특정 인물만(화자 id·표시 이름·id 접두사 변형). 비어 있으면 전체.
	internal static List<Hit> Query(PackLoader pack, string root, string q, int scope, int max, bool wantS, bool wantT, bool wantJ, string whoFilter = null)
	{
		List<Hit> hits = new List<Hit>();
		List<string> keys = Retriever.Keywords(q, 6);
		HashSet<string> whoSet = null;
		if (!string.IsNullOrWhiteSpace(whoFilter) && pack != null)
		{
			whoSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			string w = whoFilter.Trim();
			for (int p = 0; p < pack.People.Count; p++)
			{
				PersonaCard card = pack.People[p];
				if (card == null || string.IsNullOrEmpty(card.Id))
				{
					continue;
				}
				if (string.Equals(card.Id, w, StringComparison.OrdinalIgnoreCase)
					|| card.Id.StartsWith(w + "_", StringComparison.OrdinalIgnoreCase)
					|| (!string.IsNullOrEmpty(card.Name) && card.Name.IndexOf(w, StringComparison.OrdinalIgnoreCase) >= 0))
				{
					whoSet.Add(card.Id);
				}
			}
			if (whoSet.Count == 0)
			{
				return hits; // 해당 인물 없음
			}
		}
		if (keys.Count == 0 && whoSet == null)
		{
			return hits;
		}
		string raw = (q ?? string.Empty).Trim().ToLowerInvariant();
		if (scope != 1)
		{
			Ensure(root);
			if (wantS)
			{
				EnsureLang(root, 's');
			}
			if (wantT)
			{
				EnsureLang(root, 't');
			}
			if (wantJ)
			{
				EnsureLang(root, 'j');
			}
			lock (_lines)
			{
				for (int i = 0; i < _lines.Count; i++)
				{
					string[] r = _lines[i];
					if (whoSet != null && !whoSet.Contains(r[0]))
					{
						continue;
					}
					int s = Score(r[2], keys, raw);
					if (s == 0 && whoSet != null)
					{
						s = 1; // 키워드 없이 인물만 뽑은 경우 — 해당 화자 대사 전체
					}
					string ts = string.Empty;
					string tt = string.Empty;
					string tj = string.Empty;
					if (wantS)
					{
						lock (_zhLock)
						{
							_zhS.TryGetValue(r[1], out ts);
						}
						if (!string.IsNullOrEmpty(ts))
						{
							s += Score(ts, keys, raw);
						}
					}
					if (wantT)
					{
						lock (_zhLock)
						{
							_zhT.TryGetValue(r[1], out tt);
						}
						if (!string.IsNullOrEmpty(tt))
						{
							s += Score(tt, keys, raw);
						}
					}
					if (wantJ)
					{
						lock (_zhLock)
						{
							_zhJ.TryGetValue(r[1], out tj);
						}
						if (!string.IsNullOrEmpty(tj))
						{
							s += Score(tj, keys, raw);
						}
					}
					if (s <= 0)
					{
						continue;
					}
					hits.Add(new Hit { Kind = "line", Who = r[0], Key = r[1], Script = r[3], TextKo = r[2], TextS = ts, TextT = tt, TextJ = tj, Score = s });
				}
			}
		}
		if (scope != 0 && pack != null)
		{
			for (int p = 0; p < pack.People.Count; p++)
			{
				PersonaCard card = pack.People[p];
				if (card == null || card.Intro == null || card.Intro.Count == 0)
				{
					continue;
				}
				if (whoSet != null && !whoSet.Contains(card.Id))
				{
					continue;
				}
				string bio = Unesc(string.Join(" ", card.Intro.ToArray()));
				if (!string.IsNullOrEmpty(card.Title))
				{
					bio = card.Title + " · " + bio;
				}
				int s = Score(bio, keys, raw);
				if (!string.IsNullOrEmpty(card.Name))
				{
					string nm = card.Name.ToLowerInvariant();
					for (int k = 0; k < keys.Count; k++)
					{
						if (nm.IndexOf(keys[k], StringComparison.OrdinalIgnoreCase) >= 0)
						{
							s += 6; // 전기 본문보다 «이름으로 부른» 검색을 우대
						}
					}
				}
				if (s <= 0)
				{
					continue;
				}
				hits.Add(new Hit { Kind = "bio", Who = card.Id, Key = string.Empty, TextKo = Excerpt(bio, keys, 80), Score = s + 2 }); // 전기 본문은 값어치↑
			}
		}
		hits.Sort(delegate(Hit a, Hit b)
		{
			return b.Score.CompareTo(a.Score);
		});
		if (hits.Count > max)
		{
			hits.RemoveRange(max, hits.Count - max);
		}
		for (int h = 0; h < hits.Count; h++)
		{
			if (hits[h].Kind == "line")
			{
				hits[h].Mood = MoodFor(root ?? string.Empty, hits[h].Script, hits[h].Key); // 윗칸만 — 최대 max개 lua 조회
			}
		}
		return hits;
	}

	private static int Score(string text, List<string> keys, string raw)
	{
		string t = text.ToLowerInvariant();
		int s = 0;
		if (raw.Length >= 2 && t.IndexOf(raw, StringComparison.Ordinal) >= 0)
		{
			s += 12; // 통구일치 — 최우선
		}
		for (int k = 0; k < keys.Count; k++)
		{
			string key = keys[k].ToLowerInvariant();
			int idx = 0;
			while ((idx = t.IndexOf(key, idx, StringComparison.Ordinal)) >= 0)
			{
				s += (key.Length >= 3) ? 2 : 1;
				idx += key.Length;
			}
		}
		return s;
	}

	// 한 행 표시 길이 제한(0.60.3 — 대사·대역은 «같은 문장» 전체를 보여주는 쪽이 원칙, 아주 긴 것만 잘라 표시)
	internal static string Clip(string s, int n)
	{
		if (string.IsNullOrEmpty(s))
		{
			return string.Empty;
		}
		return (s.Length > n) ? (s.Substring(0, n) + "…") : s;
	}

	private static string Excerpt(string text, List<string> keys, int radius)
	{
		string t = text.Replace('\r', ' ').Replace('\n', ' ');
		string low = t.ToLowerInvariant();
		int at = -1;
		if (keys.Count > 0)
		{
			for (int k = 0; k < keys.Count && at < 0; k++)
			{
				at = low.IndexOf(keys[k].ToLowerInvariant(), StringComparison.Ordinal);
			}
		}
		if (at < 0)
		{
			return (t.Length > 160) ? (t.Substring(0, 160) + "…") : t;
		}
		int st = Math.Max(0, at - radius);
		int en = Math.Min(t.Length, at + keys[0].Length + radius);
		return ((st > 0) ? "…" : string.Empty) + t.Substring(st, en - st) + ((en < t.Length) ? "…" : string.Empty);
	}

	private static string Unesc(string s)
	{
		if (string.IsNullOrEmpty(s) || s.IndexOf('\\') < 0)
		{
			return s ?? string.Empty;
		}
		return s.Replace("\\r\\n", " ").Replace("\\n", " ").Replace("\\r", " ").Replace("\\t", " ");
	}

	// «소설 작성» 말표본 — 선택 인물의 실제 대사 몇 줄(system 주입용).
	internal static List<string> StyleSamples(PackLoader pack, string id, int n)
	{
		List<string> outp = new List<string>();
		if (pack == null || string.IsNullOrEmpty(id))
		{
			return outp;
		}
		List<string[]> lines = pack.Lines(id, 240);
		if (lines == null || lines.Count == 0)
		{
			return outp;
		}
		int step = Math.Max(1, lines.Count / Math.Max(1, n));
		for (int i = 0; i < lines.Count && outp.Count < n; i += step)
		{
			string t = lines[i][1];
			if (t.Length >= 4 && t.Length <= 42)
			{
				outp.Add(t);
			}
		}
		return outp;
	}

	// ── 0.60.1 «번역» 참고 표본 ──────────────────────────────────────────────────────
	// 한국어 말투 줄 — 한국어·일본어·영어 결과용(어휘·문어체 register 전달).
	internal static List<string> StyleLines(string root, int n)
	{
		List<string> outp = new List<string>();
		Ensure(root);
		lock (_lines)
		{
			if (_lines.Count == 0)
			{
				return outp;
			}
			int step = Math.Max(1, _lines.Count / Math.Max(1, n * 3));
			for (int i = 0; i < _lines.Count && outp.Count < n; i += step)
			{
				string[] r = _lines[i];
				string t = r[2];
				if (r[0] == "narrative" || t.Length < 8 || t.Length > 46 || t.IndexOf('{') >= 0)
				{
					continue;
				}
				outp.Add(t);
			}
		}
		return outp;
	}

	// 한글 ↔ 중국어 실제 대역 쌍 — pack\lean 의 동일 덤(lean_Korean / lean_Chinese*)을 키로 붙인다.
	// (간체·정체는 열만 바꿔 같은 표 사용) {key, 한국어, 중국어}
	private static string _pairLang = string.Empty;

	private static readonly List<string[]> _pairs = new List<string[]>();

	internal static List<string[]> Pairs(string root, bool traditional, int n)
	{
		string lang = traditional ? "t" : "s";
		lock (_pairs)
		{
			if (string.Equals(_pairLang, lang, StringComparison.Ordinal) && _pairs.Count > 0)
			{
				return Sample(_pairs, n);
			}
		}
		Dictionary<string, string> ko = new Dictionary<string, string>(StringComparer.Ordinal);
		string koPath = Path.Combine(root ?? string.Empty, Path.Combine("lean", "lean_Korean.tsv"));
		if (File.Exists(koPath))
		{
			try
			{
				using StreamReader sr = new StreamReader(koPath, Encoding.UTF8);
				string l;
				while ((l = sr.ReadLine()) != null)
				{
					if (l.Length == 0 || l[0] == '#')
					{
						continue;
					}
					int tab = l.IndexOf('\t');
					if (tab <= 0 || l.IndexOf('\t', tab + 1) >= 0)
					{
						continue; // 본문에 탭이 하나만(정규 2열)
					}
					ko[l.Substring(0, tab)] = Unesc(l.Substring(tab + 1));
				}
			}
			catch
			{
				return new List<string[]>();
			}
		}
		else
		{
			return new List<string[]>();
		}
		string zhPath = Path.Combine(root ?? string.Empty, Path.Combine("lean", traditional ? "lean_ChineseTraditional.tsv" : "lean_ChineseSimplified.tsv"));
		if (!File.Exists(zhPath))
		{
			return new List<string[]>();
		}
		List<string[]> all = new List<string[]>();
		try
		{
			using StreamReader sr2 = new StreamReader(zhPath, Encoding.UTF8);
			string l2;
			while ((l2 = sr2.ReadLine()) != null)
			{
				if (l2.Length == 0 || l2[0] == '#')
				{
					continue;
				}
				int tab2 = l2.IndexOf('\t');
				if (tab2 <= 0 || l2.IndexOf('\t', tab2 + 1) >= 0)
				{
					continue;
				}
				string key = l2.Substring(0, tab2);
				if (key.Length < 7 || key.Substring(0, 7) != "Story/D")
				{
					continue; // 인물 대사만 — 어휘·말투 표본이 목적
				}
				string zh = Unesc(l2.Substring(tab2 + 1));
				if (zh.Length < 4 || zh.Length > 30 || zh.IndexOf('{') >= 0)
				{
					continue;
				}
				string k;
				if (!ko.TryGetValue(key, out k) || k.Length < 8 || k.Length > 60 || k.IndexOf('{') >= 0)
				{
					continue;
				}
				all.Add(new string[3] { key, k, zh });
			}
		}
		catch
		{
			return new List<string[]>();
		}
		lock (_pairs)
		{
			_pairs.Clear();
			_pairs.AddRange(all);
			_pairLang = lang;
		}
		return Sample(_pairs, n);
	}

	private static readonly Random _pairRnd = new Random(20261217);

	private static List<string[]> Sample(List<string[]> pool, int n)
	{
		List<string[]> outp = new List<string[]>();
		if (pool.Count == 0 || n <= 0)
		{
			return outp;
		}
		int step = Math.Max(1, pool.Count / Math.Max(1, n));
		for (int i = 0; i < pool.Count && outp.Count < n; i += step)
		{
			outp.Add(pool[i]);
		}
		return outp;
	}
}
