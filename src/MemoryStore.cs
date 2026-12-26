using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using BepInEx;

namespace LOMChat;

// ── 장기 기억 저장소 (0.59.0) — «독립모드의 기억력» 프로젝트 ─────────────────────────
// 설계 참조: Karpathy «LLM Wiki»(2026-04 gist) 3층 구조 + Claude Code 자동 메모리 문서.
//   모든 것은 개인 PC «로컬 폴더»에서만 동작한다(외부 업로드·저장소 없음):
//     memory\SCHEMA.md     — 스키마(유지 규칙) 문서. HOOK 3조 요약 + 계층 설명.
//     memory\GUIDELINES.md — «사용자 지침». 사용자가 2회 이상 반복한 첨언 → HOOK이 자동 지침화. 직접 편집도 가능.
//     memory\raw\          — 불변 원본 층. USER_LOG.tsv(모든 발화 원장) + INDEX.tsv(반복 색인). 세션 파일 자체도 원본.
//     memory\wiki\         — LLM이 정리하는 지식 층. MEMORY.md(색인, 주제별 1줄) + <인물>.md(주제별 기억).
//   HOOK(매 지시·매 발화):
//     ① 반복 검출 — 사용자 발화가 기존 색인과 유사하면 횟수++, 2회째에 GUIDELINES.md로 자동 승격(프롬프트 «사용자 지침»으로 주입).
//     ② 확장 사고·승인 HOOK — 프롬프트 고정 규칙(PromptBuilder/L10n)으로 매 요청 주입.
//   초기 세팅(선택): 기존 세션 스캔 → 색인·반복 승격 → (서버가 켜져 있으면) 인물별 대화 요약 → wiki.
//     PC 성능에 따라 수십 분~수 시간. «건너뛰기» 가능 — 건너뛰어도 대화가 정상 동작하고 HOOK은 대화 중 계속 축적된다.
internal static class MemoryStore
{
	private static string _root;

	internal static string Root
	{
		get
	{
			if (string.IsNullOrEmpty(_root))
			{
				_root = Path.Combine(Paths.ConfigPath, "LOMChat", "memory");
			}
			return _root;
		}
	}

	private static string GuidelinesPath => Path.Combine(Root, "GUIDELINES.md");

	private static string SchemaPath => Path.Combine(Root, "SCHEMA.md");

	private static string RawDir => Path.Combine(Root, "raw");

	private static string UserLogPath => Path.Combine(RawDir, "USER_LOG.tsv");

	private static string IndexPath => Path.Combine(RawDir, "INDEX.tsv");

	private static string WikiDir => Path.Combine(Root, "wiki");

	private static string MemoryIndexPath => Path.Combine(WikiDir, "MEMORY.md");

	private static string SetupStatePath => Path.Combine(Root, "SETUP_STATE.tsv");

	internal static bool IsReady
	{
		get
		{
			try
			{
				return File.Exists(GuidelinesPath) && File.Exists(SchemaPath);
			}
			catch
			{
				return false;
			}
		}
	}

	// ── 스캐폴딩 ─────────────────────────────────────────────────────────────────────
	internal static void EnsureScaffold()
	{
		Directory.CreateDirectory(Root);
		Directory.CreateDirectory(RawDir);
		Directory.CreateDirectory(WikiDir);
		if (!File.Exists(SchemaPath))
		{
			File.WriteAllText(SchemaPath, SchemaText(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
		}
		if (!File.Exists(GuidelinesPath))
		{
			StringBuilder sb = new StringBuilder();
			sb.Append("# 사용자 지침 (LOMChat 장기 기억)\n");
			sb.Append("# «반복 첨언 2회 이상» HOOK이 자동 추가하거나, 사용자가 직접 편집한다.\n");
			sb.Append("# 각 줄은 «- [날짜] (반복 회수) 내용» 형식. 프롬프트의 [사용자 지침] 블록으로 주입된다.\n");
			File.WriteAllText(GuidelinesPath, sb.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
		}
		if (!File.Exists(MemoryIndexPath))
		{
			File.WriteAllText(MemoryIndexPath, "# 장기 기억 색인\n# 각 줄 = «- 파일명: 한 줄 요약». 상세는 wiki 폴더의 주제 파일.\n", new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
		}
	}

	private static string SchemaText()
	{
		StringBuilder sb = new StringBuilder();
		sb.Append("# LOMChat 장기 기억 — 스키마 (LLM Wiki 3층 구조, Karpathy 2026)\n");
		sb.Append("\n");
		sb.Append("## 계층\n");
		sb.Append("- raw\\  : 불변 원본. 세션 파일(sessions\\)과 USER_LOG.tsv·INDEX.tsv. 읽기만 하고 고치지 않는다.\n");
		sb.Append("- wiki\\ : LLM이 소유·유지하는 지식층. MEMORY.md(색인)와 주제 파일. 누적·교차참조, 쿼리마다 재합성하지 않는다(컴파일 방식).\n");
		sb.Append("- SCHEMA.md(이 문서) + GUIDELINES.md : 유지 규칙과 사용자 지침.\n");
		sb.Append("\n");
		sb.Append("## 작업 3종\n");
		sb.Append("- Ingest : 새 발화/세션 → raw 색인 → 반복 2회↑ → GUIDELINES.md 자동 승격 → (선택) LLM 요약 → wiki\\<주제>.md + MEMORY.md 색인 줄.\n");
		sb.Append("- Query  : 대화 시 GUIDELINES.md + MEMORY.md(+주제 파일)을 프롬프트 «사용자 지침»·«장기 기억» 블록으로 주입(분량 상한 존재).\n");
		sb.Append("- Lint   : 색인 상한(1500항목)·USER_LOG 상한(5000줄) 초과 시 오래된 것부터 정리. 지침(GUIDELINES)은 자동 삭제하지 않는다.\n");
		sb.Append("\n");
		sb.Append("## HOOK (매 지시·매 발화 엄격 준수)\n");
		sb.Append("1. «사용자 지침»이 있으면 최우선으로 준수한다. 반복 지적은 지침화되어 있으므로 같은 실수를 반복하지 않는다.\n");
		sb.Append("2. 지시문 문언에만 매달리지 말고 맥락(상황·관계·감정·의도)을 파악해 확장적으로 사고한다.\n");
		sb.Append("3. «작업» 실행(게임 상태 변경·명령·글쓰기 등) 전에는 이해한 바를 정리해 출력하고 사용자 승인을 받은 뒤 실행한다.\n");
		sb.Append("\n");
		sb.Append("모든 데이터는 이 PC «로컬 폴더»에만 저장된다. 외부 전송·원격 저장소 없음.\n");
		return sb.ToString();
	}

	// ── 반복 검출 (HOOK ①) ───────────────────────────────────────────────────────────
	private sealed class Entry
	{
		internal string Norm = string.Empty; // 정규화 텍스트 (색인 키)
		internal int Count = 1;
		internal string First = string.Empty;
		internal string Last = string.Empty;
		internal string Char = string.Empty;
		internal string Excerpt = string.Empty; // 지침 승격용 원문 발췌
	}

	private static List<Entry> _index;
	private static bool _indexDirty;

	private static List<Entry> LoadIndex()
	{
		List<Entry> list = new List<Entry>();
		try
		{
			if (File.Exists(IndexPath))
			{
				foreach (string line in File.ReadLines(IndexPath, Encoding.UTF8))
				{
					string[] array = line.Split('\t');
					if (array.Length < 5)
					{
						continue;
					}
					Entry entry = new Entry();
					int.TryParse(array[0], out entry.Count);
					entry.First = array[1];
					entry.Last = array[2];
					entry.Char = array[3];
					entry.Norm = array[4];
					if (array.Length > 5)
					{
						entry.Excerpt = array[5];
					}
					list.Add(entry);
				}
			}
		}
		catch
		{
		}
		return list;
	}

	private static void SaveIndex()
	{
		try
		{
			Directory.CreateDirectory(RawDir);
			List<Entry> list = _index;
			if (list.Count > 1500) // Lint — 오래된 것(Last 기준)부터 정리
			{
				list.Sort(delegate(Entry a, Entry b) { return string.CompareOrdinal(a.Last, b.Last); });
				list.RemoveRange(0, list.Count - 1500);
			}
			StringBuilder sb = new StringBuilder();
			for (int i = 0; i < list.Count; i++)
			{
				Entry entry = list[i];
				sb.Append(entry.Count).Append('\t').Append(entry.First).Append('\t').Append(entry.Last)
					.Append('\t').Append(SafeCell(entry.Char)).Append('\t').Append(SafeCell(entry.Norm))
					.Append('\t').Append(SafeCell(entry.Excerpt)).Append('\n');
			}
			File.WriteAllText(IndexPath, sb.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
		}
		catch
		{
		}
	}

	private static string SafeCell(string s)
	{
		return (s ?? string.Empty).Replace('\t', ' ').Replace('\n', ' ').Replace('\r', ' ');
	}

	internal static string Normalize(string s)
	{
		if (string.IsNullOrEmpty(s))
		{
			return string.Empty;
		}
		StringBuilder sb = new StringBuilder(s.Length);
		foreach (char c in s.ToLowerInvariant())
		{
			if (char.IsWhiteSpace(c) || ".,!?~·・。、!?,;:\"\'«»()[]{}<>|—–-/\\@#$%^&*_+=`".IndexOf(c) >= 0)
			{
				continue;
			}
			sb.Append(c);
		}
		return sb.ToString();
	}

	private static HashSet<string> Bigrams(string s)
	{
		HashSet<string> hashSet = new HashSet<string>(StringComparer.Ordinal);
		for (int i = 0; i + 1 < s.Length; i++)
		{
			hashSet.Add(s.Substring(i, 2));
		}
		return hashSet;
	}

	// 유사도 — 글자 2-gram Jaccard + 포함률(짧은 발화가 긴 발화에 통째로 포함되는 경우).
	internal static double Similarity(string a, string b)
	{
		if (string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b))
		{
			return 0.0;
		}
		if (a == b)
		{
			return 1.0;
		}
		HashSet<string> hashSet = Bigrams(a);
		HashSet<string> hashSet2 = Bigrams(b);
		int num = 0;
		foreach (string item in hashSet)
		{
			if (hashSet2.Contains(item))
			{
				num++;
			}
		}
		double num2 = (double)num / (double)(hashSet.Count + hashSet2.Count - num);
		double num3 = (double)num / (double)Math.Min(hashSet.Count, hashSet2.Count);
		return Math.Max(num2, num3 * 0.92);
	}

	// 사용자 발화 1건 처리. «지침 승격»이 일어나면 그 메모리 줄을 반환한다(로그용), 없으면 null.
	//   silent=true면 초기 세팅의 과거 발화 재색인 — 승격은 해도 로그만 남기고 반환 값은 쓴다.
	internal static string OnUserMessage(string text, string charKey, bool silent = false)
	{
		if (text == null)
		{
			return null;
		}
		string text2 = Normalize(text);
		if (text2.Length < 6)
		{
			return null; // 인사어·짧은 반응은 색인하지 않는다
		}
		string today = DateTime.Now.ToString("yyyy-MM-dd");
		if (_index == null)
		{
			_index = LoadIndex();
		}
		Entry entry = null;
		double best = 0.0;
		for (int i = 0; i < _index.Count; i++)
		{
			double num = Similarity(text2, _index[i].Norm);
			if (num > best)
			{
				best = num;
				entry = _index[i];
			}
		}
		string result = null;
		if (entry != null && best >= 0.6)
		{
			entry.Count++;
			entry.Last = today;
			if (!string.IsNullOrEmpty(charKey))
			{
				entry.Char = charKey;
			}
			if (entry.Count == 2 && IsDirective(text))
			{
				Promote(entry, text);
				result = "[기억 HOOK] 반복 2회 감지 → «사용자 지침»으로 승격: " + Excerpt(text, 120);
			}
		}
		else
		{
			entry = new Entry();
			entry.Norm = text2;
			entry.First = today;
			entry.Last = today;
			entry.Char = charKey ?? string.Empty;
			entry.Excerpt = Excerpt(text, 300);
			_index.Add(entry);
		}
		_indexDirty = true;
		AppendUserLog(today, charKey, text2, text);
		SaveIndex();
		return result;
	}

	// «사용자 지침» 승격 대상 판정 — 질문(어때/어떻게/왜…)은 지침이 아니다.
	//   반복해서 묻는 질문이 지침으로 승격돼 프롬프트에 들어가지 않게 한다(0.60.94).
	private static bool IsDirective(string text)
	{
		string t = (text ?? string.Empty).Trim();
		if (t.Length == 0)
		{
			return false;
		}
		if (t.EndsWith("?", StringComparison.Ordinal) || t.EndsWith("？", StringComparison.Ordinal))
		{
			return false;
		}
		string[] qmarks = { "어떻게", "어때", "어디", "언제", "누구", "무엇", "왜", "을까", "겠지", "나요", "까요", "느냐", "吗", "什么", "为什么", "怎么", "哪里", "何时", "誰", "何", "なぜ", "か？", "？", "？" };
		for (int i = 0; i < qmarks.Length; i++)
		{
			if (t.IndexOf(qmarks[i], StringComparison.Ordinal) >= 0)
			{
				return false;
			}
		}
		return true;
	}

	private static void Promote(Entry entry, string originalText)
	{
		try
		{
			EnsureScaffold();
			StringBuilder sb = new StringBuilder();
			sb.Append("- [").Append(DateTime.Now.ToString("yyyy-MM-dd")).Append("] (반복 2회) ")
				.Append(Excerpt(originalText ?? entry.Excerpt ?? entry.Norm, 300)).Append('\n');
			File.AppendAllText(GuidelinesPath, sb.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
		}
		catch
		{
		}
	}

	private static long _logLines;

	private static void AppendUserLog(string today, string charKey, string norm, string original)
	{
		try
		{
			Directory.CreateDirectory(RawDir);
			if (_logLines == 0 && File.Exists(UserLogPath))
			{
				try
				{
					_logLines = File.ReadLines(UserLogPath, Encoding.UTF8).Count();
				}
				catch
				{
					_logLines = 0;
				}
			}
			if (_logLines > 5000)
			{
				// Lint — 절반으로 줄이고 계속 (원본 세션 파일은 불변이라 유실 없음)
				List<string> list = new List<string>(File.ReadLines(UserLogPath, Encoding.UTF8));
				list.RemoveRange(0, list.Count / 2);
				File.WriteAllLines(UserLogPath, list.ToArray(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
				_logLines = list.Count;
			}
			File.AppendAllText(UserLogPath, today + "\t" + SafeCell(charKey) + "\t" + SafeCell(norm) + "\t" + SafeCell(Excerpt(original, 300)) + "\n", new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
			_logLines++;
		}
		catch
		{
		}
	}

	private static string Excerpt(string s, int max)
	{
		if (string.IsNullOrEmpty(s))
		{
			return string.Empty;
		}
		string text = s.Replace('\n', ' ').Replace('\r', ' ').Trim();
		return ((text.Length > max) ? (text.Substring(0, max) + "…") : text);
	}

	// ── 프롬프트 주입text ─────────────────────────────────────────────────────────────
	internal static int GuidelinesCount()
	{
		try
		{
			if (!File.Exists(GuidelinesPath))
			{
				return 0;
			}
			int num = 0;
			foreach (string line in File.ReadLines(GuidelinesPath, Encoding.UTF8))
			{
				if (line.StartsWith("- [", StringComparison.Ordinal))
				{
					num++;
				}
			}
			return num;
		}
		catch
		{
			return 0;
		}
	}

	internal static int IndexCount()
	{
		if (_index == null)
		{
			_index = LoadIndex();
		}
		return _index.Count;
	}

	internal static string StatusLine()
	{
		return "지침 " + GuidelinesCount() + "건 · 색인 " + IndexCount() + "항목 · 기억 " + FactsText(100000).Length + "자";
	}

	// «사용자 지침» 블록 — 상한자 이상이면 «최신» 것만(오래된 지침은 버리지 않고 파일엔 남는다).
	internal static string GuidelinesText(int cap)
	{
		try
		{
			if (!File.Exists(GuidelinesPath))
			{
				return string.Empty;
			}
			List<string> list = new List<string>();
			foreach (string line in File.ReadLines(GuidelinesPath, Encoding.UTF8))
			{
				if (line.StartsWith("- [", StringComparison.Ordinal))
				{
					list.Add(line);
				}
			}
			StringBuilder sb = new StringBuilder();
			for (int i = list.Count - 1; i >= 0; i--)
			{
				string text = sb.ToString();
				if (text.Length + list[i].Length + 1 > cap)
				{
					break;
				}
				sb.Insert(0, list[i] + "\n");
			}
			return sb.ToString();
		}
		catch
		{
			return string.Empty;
		}
	}

	// «장기 기억» 블록 — MEMORY.md 색인 + 주제 파일 본문(cap자 안에서 합친다).
	//   mem0식 다중 신호 랭킹: 엔티티(현재 인물 id와 파일명·본문 일치) + 키워드 유사도(질의 2-gram)
	//   + 최신 수정순(동점 tie-break). query/charKey가 없으면 기존처럼 최신순이다.
	internal static string FactsText(int cap, string query = null, string charKey = null)
	{
		try
		{
			StringBuilder sb = new StringBuilder();
			// 0.60.93 — 장기 기억은 지금 대화 상대(단체방이면 멤버들)의 파일만 넣는다.
			//          다른 인물의 모델·위키·색인 줄이 질의 단어와 우연히 닮았다는 이유로
			//          섞이던 문제 수정. charKey가 없으면 전체(진단용).
			List<string> keys = new List<string>();
			if (!string.IsNullOrEmpty(charKey))
			{
				if (charKey.StartsWith("단체+", StringComparison.Ordinal))
				{
					keys.AddRange(charKey.Substring(3).Split(','));
				}
				else
				{
					keys.Add(charKey);
				}
			}
			bool restrict = keys.Count > 0;
			if (File.Exists(MemoryIndexPath))
			{
				foreach (string line in File.ReadLines(MemoryIndexPath, Encoding.UTF8))
				{
					if (line.StartsWith("- ", StringComparison.Ordinal))
					{
						if (restrict)
						{
							bool mine = false;
							for (int ki = 0; ki < keys.Count; ki++)
							{
								if (line.StartsWith("- " + keys[ki] + ".md:", StringComparison.OrdinalIgnoreCase))
								{
									mine = true;
									break;
								}
							}
							if (!mine)
							{
								continue;
							}
						}
						if (sb.Length + line.Length + 1 > cap)
						{
							break;
						}
						sb.Append(line).Append('\n');
					}
				}
			}
			if (!Directory.Exists(WikiDir))
			{
				return sb.ToString();
			}
			// Mental Models 상시 페이지 — 조회 없이 먼저 읽는다(최신 수정순, cap 공유).
			string modelsDir = Path.Combine(WikiDir, "_models");
			if (Directory.Exists(modelsDir))
			{
				List<string> models = new List<string>(Directory.GetFiles(modelsDir, "*.md"));
				models.Sort(delegate(string a, string b) { return File.GetLastWriteTime(b).CompareTo(File.GetLastWriteTime(a)); });
				foreach (string mf in models)
				{
					if (restrict && !keys.Exists((string k) => string.Equals(Path.GetFileNameWithoutExtension(mf), k, StringComparison.OrdinalIgnoreCase)))
					{
						continue;
					}
					if (sb.Length >= cap)
					{
						break;
					}
					try
					{
						string mtext = File.ReadAllText(mf, Encoding.UTF8);
						if (string.IsNullOrWhiteSpace(mtext))
						{
							continue;
						}
						int mnum = Math.Min(mtext.Length, cap - sb.Length);
						sb.Append("── ").Append(Path.GetFileNameWithoutExtension(mf)).Append(" (모델) ──\n");
						sb.Append(mtext, 0, mnum);
						if (mnum < mtext.Length)
						{
							sb.Append("…");
						}
						sb.Append('\n');
					}
					catch
					{
					}
				}
			}
			string qNorm = string.IsNullOrEmpty(query) ? null : Normalize(query);
			Temporal temporal = TemporalClass(query);
			List<Scored> scored = new List<Scored>();
			foreach (string file in Directory.GetFiles(WikiDir, "*.md"))
			{
				if (restrict && !keys.Exists((string k) => string.Equals(Path.GetFileNameWithoutExtension(file), k, StringComparison.OrdinalIgnoreCase)))
				{
					continue; // 지금 대화 상대가 아닌 인물의 위키는 넣지 않는다
				}
				if (string.Equals(Path.GetFileName(file), "MEMORY.md", StringComparison.OrdinalIgnoreCase))
				{
					continue; // 색인 줄은 위에서 이미 넣었다 — 주제 파일만 본문으로
				}
				string text;
				try
				{
					text = File.ReadAllText(file, Encoding.UTF8);
				}
				catch
				{
					continue;
				}
				if (string.IsNullOrWhiteSpace(text))
				{
					continue;
				}
				double score = 0.0;
				string stem = Path.GetFileNameWithoutExtension(file);
				if (!string.IsNullOrEmpty(charKey)
					&& (string.Equals(stem, charKey, StringComparison.OrdinalIgnoreCase)
						|| text.IndexOf(charKey, StringComparison.OrdinalIgnoreCase) >= 0))
				{
					score += 2.0; // 엔티티 부스트 — 지금 대화 상대의 기억을 먼저
				}
				if (qNorm != null && qNorm.Length >= 2)
				{
					score += Similarity(qNorm, Normalize(text));
				}
				score += TemporalScore(text, File.GetLastWriteTime(file), temporal); // 시간 신호 + decay(Temporal.None도 decay만)
				scored.Add(new Scored { File = file, Text = text, Score = score, Mtime = File.GetLastWriteTime(file) });
			}
			scored.Sort(delegate(Scored a, Scored b)
			{
				int c = b.Score.CompareTo(a.Score);
				return (c != 0) ? c : b.Mtime.CompareTo(a.Mtime);
			});
			foreach (Scored s in scored)
			{
				if (sb.Length >= cap)
				{
					break;
				}
				int num = Math.Min(s.Text.Length, cap - sb.Length);
				sb.Append("── ").Append(Path.GetFileNameWithoutExtension(s.File)).Append(" ──\n");
				sb.Append(s.Text, 0, num);
				if (num < s.Text.Length)
				{
					sb.Append("…");
				}
				sb.Append('\n');
			}
			return sb.ToString();
		}
		catch
		{
			return string.Empty;
		}
	}

	private sealed class Scored
	{
		internal string File;
		internal string Text;
		internal double Score;
		internal DateTime Mtime;
	}

	// 시간 인식 검색(mem0 Temporal Reasoning): 질의의 시간 신호로 «현재 상태»와 «과거 이벤트»를 구분한다.
	//   NOW  = 최근 30일 날짜 줄 비율(최신 상태 우선) · PAST = 90일+ 오래된 날짜 줄 비율
	//   FUTURE = 계획·약속 어미가 든 줄 비율(예정·약속 우선). 날짜 없는 파일은 mtime으로 근사.
	private enum Temporal { None, Now, Past, Future }

	private static Temporal TemporalClass(string query)
	{
		if (string.IsNullOrEmpty(query))
		{
			return Temporal.None;
		}
		string[] past = { "예전", "과거", "옛날", "어렸을 때", "전에", "그때", "이전에", "어릴 때", "전에는", "以前", "过去", "以前", "昔", "以前", "past", "before", "ago", "when I was" };
		string[] future = { "앞으로", "다음", "계획", "약속", "내일", "앞으로는", "앞으로의", "予定", "約束", "明日", "次", "计划", "约定", "明天", "下次", "plan", "promise", "tomorrow", "next time", "upcoming" };
		string[] now = { "지금", "요즘", "최근", "현재", "지금은", "요새", "최근에", "现在", "最近", "如今", "現在", "最近", "今", "now", "recently", "currently", "these days" };
		foreach (string cue in past)
		{
			if (query.IndexOf(cue, StringComparison.OrdinalIgnoreCase) >= 0)
			{
				return Temporal.Past;
			}
		}
		foreach (string cue in future)
		{
			if (query.IndexOf(cue, StringComparison.OrdinalIgnoreCase) >= 0)
			{
				return Temporal.Future;
			}
		}
		foreach (string cue in now)
		{
			if (query.IndexOf(cue, StringComparison.OrdinalIgnoreCase) >= 0)
			{
				return Temporal.Now;
			}
		}
		return Temporal.None;
	}

	private static double TemporalScore(string text, DateTime mtime, Temporal temporal)
	{
		List<DateTime> dates = new List<DateTime>();
		foreach (string line in text.Split('\n'))
		{
			DateTime d;
			if (line.StartsWith("- [", StringComparison.Ordinal) && line.Length > 12
				&& DateTime.TryParse(line.Substring(3, 10), out d))
			{
				dates.Add(d);
			}
		}
		if (dates.Count == 0)
		{
			dates.Add(mtime);
		}
		DateTime now = DateTime.Now;
		int recent = 0, old = 0, plan = 0;
		string[] planCues = { "계획", "약속", "앞으로", "내일", "다음", "할 것", "가야", "计划", "约定", "明天", "下次", "計画", "約束", "明日", "次", "plan", "promise", "tomorrow", "next" };
		foreach (string line in text.Split('\n'))
		{
			foreach (string cue in planCues)
			{
				if (line.IndexOf(cue, StringComparison.OrdinalIgnoreCase) >= 0)
				{
					plan++;
					break;
				}
			}
		}
		foreach (string line in text.Split('\n'))
		{
			if (line.IndexOf(" [만료 ", StringComparison.Ordinal) >= 0)
			{
				old++; // 대체된 사실은 유효 기간이 끝난 것 — 현재 상태 질의에서 밀리고 과거 질의에서 앞선다
			}
		}
		foreach (DateTime d in dates)
		{
			double age = (now - d).TotalDays;
			if (age <= 30)
			{
				recent++;
			}
			if (age >= 90)
			{
				old++;
			}
		}
		double bonus = 0.0;
		switch (temporal)
		{
		case Temporal.Now:
			bonus = 0.5 * (double)recent / dates.Count;
			break;
		case Temporal.Past:
			bonus = 0.5 * (double)old / dates.Count;
			break;
		case Temporal.Future:
			bonus = 0.4 * Math.Min(1.0, (double)plan / Math.Max(1, dates.Count));
			break;
		}
		// 결정적 decay(LongMemory): 180일+ 오래됐고 증거 횟수 [x2] 이상이 없는 줄은 가라앉는다.
		//   과거 질의에서는 old 보너스가 decay를 상쇄한다(역사적 진실은 지우지 않는다).
		int decayed = 0;
		foreach (string line in text.Split('\n'))
		{
			if (!line.StartsWith("- [", StringComparison.Ordinal) || line.IndexOf(" [만료 ", StringComparison.Ordinal) >= 0)
			{
				continue;
			}
			DateTime d;
			if (line.Length > 12 && DateTime.TryParse(line.Substring(3, 10), out d) && (now - d).TotalDays >= 180)
			{
				int px = line.LastIndexOf(" [x", StringComparison.Ordinal);
				int n = 1;
				if (px > 0 && line.EndsWith("]", StringComparison.Ordinal)
					&& int.TryParse(line.Substring(px + 3, line.Length - px - 4), out n))
				{
					if (n < 2)
					{
						decayed++;
					}
				}
				else
				{
					decayed++;
				}
			}
		}
		if (decayed > 0 && temporal != Temporal.Past)
		{
			bonus -= 0.3 * (double)decayed / dates.Count;
		}
		return bonus;
	}

	// ── 사실 추출 (mem0식 ADD-only, 매 메시지 1회) ────────────────────────────────────────
	//   응답을 받은 뒤 백그라운드에서 LLM 1회 호출로 «지속적인 사실»만 뽑아 wiki/<charKey>.md에
	//   추가한다. 기존 줄은 절대 덮지 않고(ADD-only), 같은 줄은 중복 추가하지 않는다.
	//   llm(system, user) → 응답 텍스트(JSON 배열 기대). 실패·빈 결과는 조용히 무시한다.
	internal static int ExtractFacts(string userText, string assistantText, string charKey, Func<string, string, string> llm)
	{
		try
		{
			if (llm == null || string.IsNullOrWhiteSpace(userText) || string.IsNullOrWhiteSpace(assistantText))
			{
				return 0;
			}
			if (Normalize(userText).Length < 6)
			{
				return 0;
			}
			string key = string.IsNullOrEmpty(charKey) ? "general" : PackLoader.SafeName(charKey);
			EnsureScaffold();
			string file = Path.Combine(WikiDir, key + ".md");
			if (!File.Exists(file))
			{
				File.WriteAllText(file, "# " + key + "\n", new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
			}
			// 기존 사실 목록 — 새 사실이 기존 사실을 대체하면 supersedes로 그 인덱스를 알려 준다.
			List<string> existingLines = new List<string>();
			foreach (string l in File.ReadAllLines(file, Encoding.UTF8))
			{
				if (l.StartsWith("- [", StringComparison.Ordinal))
				{
					existingLines.Add(l);
				}
			}
			string sys = "Extract durable facts from this chat exchange for long-term memory. "
				+ "Keep only facts worth remembering across sessions: user preferences, relationships, "
				+ "goals, decisions, personal details, and things the character should know about the user. "
				+ "Skip transient chat, greetings, and game lore. Write each fact in the same language as the user's message. "
				+ "Reply with a JSON array of objects {\"text\": fact, \"supersedes\": index} (max 5), or [] if nothing durable. "
				+ "Set supersedes to the 0-based index of an existing fact that this new fact replaces (same subject, changed state), otherwise null. "
				+ "Example: [{\"text\": \"User now lives in Busan\", \"supersedes\": 0}]";
			string usr = "Existing facts (0-based index):\n"
				+ ((existingLines.Count > 0) ? string.Join("\n", existingLines.ToArray()) : "(none)")
				+ "\n\nUser: " + Excerpt(userText, 2000) + "\nAssistant: " + Excerpt(assistantText, 2000);
			string answer = llm(sys, usr);
			if (string.IsNullOrWhiteSpace(answer))
			{
				return 0;
			}
			List<FactItem> facts = ParseFacts(answer);
			if (facts.Count == 0)
			{
				return 0;
			}
			// 대체 표시(Graphiti validity window): 옛 줄은 지우지 않고 [만료 <날짜>]를 붙인다.
			foreach (FactItem fi in facts)
			{
				if (fi.Supersedes >= 0 && fi.Supersedes < existingLines.Count)
				{
					MarkSuperseded(file, existingLines[fi.Supersedes], fi.Text);
				}
			}
			List<string> fresh = new List<string>();
			foreach (FactItem fi in facts)
			{
				string clean = RedactSecrets(fi.Text.Replace('\n', ' ').Replace('\r', ' ').Trim());
				if (clean.Length <= 2)
				{
					continue;
				}
				if (MergeIntoObservation(file, clean))
				{
					continue; // 기존 관찰에 증거 1회 추가(덮어쓰기 없음)
				}
				string line = "- [" + DateTime.Now.ToString("yyyy-MM-dd") + "] " + clean;
				if (line.Length > 12)
				{
					fresh.Add(line);
				}
			}
			if (fresh.Count > 0)
			{
				File.AppendAllText(file, string.Join("\n", fresh.ToArray()) + "\n", new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
			}
			RebuildMemoryIndex(null);
			// Mental Models(Hindsight) — 사실 10줄마다 상시 페이지를 통합 재생성(조회 없이 바로 주입).
			try
			{
				int factLines = 0;
				foreach (string l in File.ReadLines(file, Encoding.UTF8))
				{
					if (l.StartsWith("- [", StringComparison.Ordinal))
					{
						factLines++;
					}
				}
				if (factLines > 0 && factLines % 10 == 0)
				{
					RefreshMentalModel(key, llm);
				}
			}
			catch
			{
			}
			return fresh.Count;
		}
		catch
		{
			return 0;
		}
	}

	// Memory Defense — 저장 전에 비밀·PII 패턴을 가린다(45종 중 자주 나오는 형태).
	//   매치한 구간은 [REDACTED]로 치환한다(사실 자체는 살리고 값만 지운다).
	private static readonly System.Text.RegularExpressions.Regex[] SecretPatterns =
	{
		new System.Text.RegularExpressions.Regex("sk-[A-Za-z0-9_-]{8,}", System.Text.RegularExpressions.RegexOptions.Compiled),
		new System.Text.RegularExpressions.Regex("(?i)(api[_-]?key|password|passwd|secret|token)\\s*[:=]\\s*\\S+", System.Text.RegularExpressions.RegexOptions.Compiled),
		new System.Text.RegularExpressions.Regex("Bearer\\s+[A-Za-z0-9._-]{8,}", System.Text.RegularExpressions.RegexOptions.Compiled),
		new System.Text.RegularExpressions.Regex("[0-9a-fA-F]{32,}", System.Text.RegularExpressions.RegexOptions.Compiled),
		new System.Text.RegularExpressions.Regex("-----BEGIN [A-Z ]*PRIVATE KEY-----", System.Text.RegularExpressions.RegexOptions.Compiled),
	};

	private static string RedactSecrets(string fact)
	{
		string s = fact;
		foreach (System.Text.RegularExpressions.Regex rx in SecretPatterns)
		{
			s = rx.Replace(s, "[REDACTED]");
		}
		return s;
	}

	// Observation 통합(Hindsight) — 새 사실이 기존 관찰 줄과 거의 같으면(유사도 ≥ 0.85)
	//   새 줄을 추가하지 않고 증거 횟수 [xN]만 올린다. 새 사실이면 false를 돌려 추가하게 한다.
	private static bool MergeIntoObservation(string file, string fact)
	{
		try
		{
			List<string> lines = new List<string>(File.ReadAllLines(file, Encoding.UTF8));
			string norm = Normalize(fact);
			if (norm.Length < 4)
			{
				return false;
			}
			int bestIdx = -1;
			double best = 0.0;
			for (int i = 0; i < lines.Count; i++)
			{
				string line = lines[i];
				if (!line.StartsWith("- [", StringComparison.Ordinal))
				{
					continue;
				}
				int close = line.IndexOf(']');
				if (close < 0)
				{
					continue;
				}
				string body = line.Substring(close + 1).Trim();
				int px = body.LastIndexOf(" [x", StringComparison.Ordinal);
				if (px > 0 && body.EndsWith("]", StringComparison.Ordinal))
				{
					body = body.Substring(0, px).Trim();
				}
				double sim = Similarity(norm, Normalize(body));
				if (sim > best)
				{
					best = sim;
					bestIdx = i;
				}
			}
			if (bestIdx < 0 || best < 0.85)
			{
				return false;
			}
			string line2 = lines[bestIdx];
			int px2 = line2.LastIndexOf(" [x", StringComparison.Ordinal);
			int n = 1;
			if (px2 > 0 && line2.EndsWith("]", StringComparison.Ordinal)
				&& int.TryParse(line2.Substring(px2 + 3, line2.Length - px2 - 4), out n))
			{
				line2 = line2.Substring(0, px2);
			}
			lines[bestIdx] = line2 + " [x" + (n + 1) + "]";
			File.WriteAllLines(file, lines.ToArray(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
			return true;
		}
		catch
		{
			return false;
		}
	}

	// Mental Models(Hindsight) — wiki/<key>.md의 사실들을 상시 답변 페이지(wiki/_models/<key>.md)로
	//   통합한다. 조회·검색 없이 프롬프트에 바로 주입되므로 FactsText가 먼저 읽는다.
	internal static void RefreshMentalModel(string key, Func<string, string, string> llm)
	{
		try
		{
			if (llm == null || string.IsNullOrEmpty(key))
			{
				return;
			}
			string src = Path.Combine(WikiDir, key + ".md");
			if (!File.Exists(src))
			{
				return;
			}
			string facts = File.ReadAllText(src, Encoding.UTF8);
			if (facts.Length < 40)
			{
				return;
			}
			string sys = "Consolidate these dated memory facts about one character into a standing profile "
				+ "for long-term memory. Keep: who the user is to this character, durable preferences, ongoing "
				+ "threads, and promises. Drop one-off chat. Write in the same language as the facts. "
				+ "Reply with plain text only (max ~600 characters), no JSON.";
			string answer = llm(sys, Excerpt(facts, 8000));
			if (string.IsNullOrWhiteSpace(answer))
			{
				return;
			}
			string dir = Path.Combine(WikiDir, "_models");
			Directory.CreateDirectory(dir);
			StringBuilder sb = new StringBuilder();
			sb.Append("# ").Append(key).Append(" — ").Append(DateTime.Now.ToString("yyyy-MM-dd")).Append('\n');
			sb.Append(answer.Trim()).Append('\n');
			File.WriteAllText(Path.Combine(dir, key + ".md"), sb.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
		}
		catch
		{
		}
	}

	private sealed class FactItem
	{
		internal string Text;
		internal int Supersedes = -1;
	}

	// 응답 파싱: [{"text": ..., "supersedes": 0|null}] 또는 옛 형식 ["...", ...] 모두 받는다.
	private static List<FactItem> ParseFacts(string answer)
	{
		List<FactItem> facts = new List<FactItem>();
		try
		{
			int start = answer.IndexOf('[');
			int end = answer.LastIndexOf(']');
			if (start < 0 || end <= start)
			{
				return facts;
			}
			object root = Json.Parse(answer.Substring(start, end - start + 1));
			if (root is List<object> arr)
			{
				foreach (object item in arr)
				{
					string s = item as string;
					if (!string.IsNullOrWhiteSpace(s))
					{
						facts.Add(new FactItem { Text = s.Trim() });
						continue;
					}
					string text = Json.GetStr(item, "text");
					if (!string.IsNullOrWhiteSpace(text))
					{
						// supersedes: 숫자(0부터) 또는 null. 문자열 숫자도 허용.
						int sup = -1;
						object sv = Json.Get(item, "supersedes");
						if (sv is long l && l >= 0 && l < int.MaxValue)
						{
							sup = (int)l;
						}
						else if (sv is double d && d >= 0)
						{
							sup = (int)d;
						}
						else if (sv is string ss && int.TryParse(ss, out var parsed) && parsed >= 0)
						{
							sup = parsed;
						}
						facts.Add(new FactItem { Text = text.Trim(), Supersedes = sup });
					}
				}
			}
		}
		catch
		{
		}
		if (facts.Count > 5)
		{
			facts.RemoveRange(5, facts.Count - 5);
		}
		return facts;
	}

	// Graphiti validity window — 대체되는 옛 줄을 지우지 않고 [만료 <오늘>]을 붙인다.
	private static void MarkSuperseded(string file, string oldLine, string newText)
	{
		try
		{
			if (oldLine.IndexOf(" [만료 ", StringComparison.Ordinal) >= 0)
			{
				return; // 이미 만료 표시됨
			}
			List<string> lines = new List<string>(File.ReadAllLines(file, Encoding.UTF8));
			for (int i = 0; i < lines.Count; i++)
			{
				if (lines[i].Trim() == oldLine.Trim())
				{
					lines[i] = lines[i].TrimEnd() + " [만료 " + DateTime.Now.ToString("yyyy-MM-dd") + "]";
					File.WriteAllLines(file, lines.ToArray(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
					return;
				}
			}
		}
		catch
		{
		}
	}

	// ── 메모리 도구 (langmem hot path) — 모델이 대화 중 직접 검색·저장한다 ─────────────────
	internal static List<string> SearchFacts(string query, string charKey, int maxLines = 5)
	{
		List<string> hits = new List<string>();
		try
		{
			if (string.IsNullOrEmpty(query) || !Directory.Exists(WikiDir))
			{
				return hits;
			}
			string qNorm = Normalize(query);
			if (qNorm.Length < 2)
			{
				return hits;
			}
			List<KeyValuePair<double, string>> scored = new List<KeyValuePair<double, string>>();
			foreach (string file in Directory.GetFiles(WikiDir, "*.md"))
			{
				if (string.Equals(Path.GetFileName(file), "MEMORY.md", StringComparison.OrdinalIgnoreCase))
				{
					continue;
				}
				foreach (string line in File.ReadAllLines(file, Encoding.UTF8))
				{
					if (!line.StartsWith("- [", StringComparison.Ordinal))
					{
						continue;
					}
					double score = Similarity(qNorm, Normalize(line));
					if (!string.IsNullOrEmpty(charKey)
						&& (string.Equals(Path.GetFileNameWithoutExtension(file), charKey, StringComparison.OrdinalIgnoreCase)
							|| line.IndexOf(charKey, StringComparison.OrdinalIgnoreCase) >= 0))
					{
						score += 0.5; // 엔티티 부스트(현재 인물 파일 우선)
					}
					if (score >= 0.25)
					{
						scored.Add(new KeyValuePair<double, string>(score, line));
					}
				}
			}
			// _models 상시 페이지는 파일 단위로 통째로 — 질의와 닮으면 통째로 올린다.
			string modelsDir = Path.Combine(WikiDir, "_models");
			if (Directory.Exists(modelsDir))
			{
				foreach (string mf in Directory.GetFiles(modelsDir, "*.md"))
				{
					string text = File.ReadAllText(mf, Encoding.UTF8);
					double score = Similarity(qNorm, Normalize(text));
					if (score >= 0.3)
					{
						scored.Add(new KeyValuePair<double, string>(score, text.Trim()));
					}
				}
			}
			scored.Sort(delegate(KeyValuePair<double, string> a, KeyValuePair<double, string> b) { return b.Key.CompareTo(a.Key); });
			for (int i = 0; i < scored.Count && hits.Count < maxLines; i++)
			{
				hits.Add(scored[i].Value);
			}
		}
		catch
		{
		}
		return hits;
	}

	internal static bool SaveFact(string charKey, string fact)
	{
		try
		{
			if (string.IsNullOrEmpty(charKey) || string.IsNullOrWhiteSpace(fact))
			{
				return false;
			}
			string clean = RedactSecrets(fact.Replace('\n', ' ').Replace('\r', ' ').Trim());
			if (clean.Length <= 2)
			{
				return false;
			}
			EnsureScaffold();
			string key = PackLoader.SafeName(charKey);
			string file = Path.Combine(WikiDir, key + ".md");
			if (!File.Exists(file))
			{
				File.WriteAllText(file, "# " + key + "\n", new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
			}
			if (MergeIntoObservation(file, clean))
			{
				return true; // 기존 관찰에 증거 추가됨
			}
			File.AppendAllText(file, "- [" + DateTime.Now.ToString("yyyy-MM-dd") + "] " + clean + "\n", new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
			RebuildMemoryIndex(null);
			return true;
		}
		catch
		{
			return false;
		}
	}

	// ── memory feedback & correction (MemOS) — 기존 사실을 자연어로 고친다 ─────────────────
	//   old(대략적인 문구)와 가장 닮은 줄을 찾아 new로 교체한다. 날짜는 유지하고 [수정 <날짜>]를 붙인다.
	internal static bool CorrectFact(string charKey, string oldText, string newText)
	{
		try
		{
			if (string.IsNullOrEmpty(charKey) || string.IsNullOrWhiteSpace(oldText) || string.IsNullOrWhiteSpace(newText))
			{
				return false;
			}
			string clean = RedactSecrets(newText.Replace('\n', ' ').Replace('\r', ' ').Trim());
			if (clean.Length <= 2)
			{
				return false;
			}
			string file = Path.Combine(WikiDir, PackLoader.SafeName(charKey) + ".md");
			if (!File.Exists(file))
			{
				return false;
			}
			List<string> lines = new List<string>(File.ReadAllLines(file, Encoding.UTF8));
			string normOld = Normalize(oldText);
			int bestIdx = -1;
			double best = 0.0;
			for (int i = 0; i < lines.Count; i++)
			{
				if (!lines[i].StartsWith("- [", StringComparison.Ordinal))
				{
					continue;
				}
				int close = lines[i].IndexOf(']');
				if (close < 0)
				{
					continue;
				}
				string body = lines[i].Substring(close + 1).Trim();
				double sim = Similarity(normOld, Normalize(body));
				if (sim > best)
				{
					best = sim;
					bestIdx = i;
				}
			}
			if (bestIdx < 0 || best < 0.6)
			{
				return false;
			}
			string line = lines[bestIdx];
			string date = line.Substring(3, Math.Min(10, line.Length - 3));
			lines[bestIdx] = "- [" + date + "] " + clean + " [수정 " + DateTime.Now.ToString("yyyy-MM-dd") + "]";
			File.WriteAllLines(file, lines.ToArray(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
			return true;
		}
		catch
		{
			return false;
		}
	}

	// 대사 블록 기억 — [블록 <접두사>] [말함|들음] 마커로 중복 없이 저장한다.
	internal static bool SaveBlockMemory(string charKey, string prefix, string kind, string hitText)
	{
		try
		{
			if (string.IsNullOrEmpty(charKey) || string.IsNullOrEmpty(prefix) || string.IsNullOrEmpty(hitText))
			{
				return false;
			}
			EnsureScaffold();
			string key = PackLoader.SafeName(charKey);
			string file = Path.Combine(WikiDir, key + ".md");
			if (!File.Exists(file))
			{
				File.WriteAllText(file, "# " + key + "\n", new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
			}
			string marker = "[블록 " + prefix + "]";
			foreach (string line in File.ReadLines(file, Encoding.UTF8))
			{
				if (line.IndexOf(marker, StringComparison.Ordinal) >= 0)
				{
					return false; // 같은 블록은 한 번만
				}
			}
			string clean = RedactSecrets(hitText.Replace('\n', ' ').Replace('\r', ' ').Trim());
			if (clean.Length <= 2)
			{
				return false;
			}
			if (clean.Length > 120)
			{
				clean = clean.Substring(0, 120) + "…";
			}
			File.AppendAllText(file, "- [" + DateTime.Now.ToString("yyyy-MM-dd") + "] " + marker + " [" + kind + "] " + clean + "\n", new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
			RebuildMemoryIndex(null);
			return true;
		}
		catch
		{
			return false;
		}
	}

	// ── forget (cognee) — 한 인물의 장기 기억만 지운다 ────────────────────────────────────
	//   wiki/<key>.md · wiki/_models/<key>.md · INDEX.tsv의 해당 인물 항목을 제거한다.
	//   USER_LOG(불변 원본)와 GUIDELINES(사용자 지침)는 건드리지 않는다.
	internal static bool Forget(string charKey)
	{
		try
		{
			if (string.IsNullOrEmpty(charKey))
			{
				return false;
			}
			string key = PackLoader.SafeName(charKey);
			int removed = 0;
			string fact = Path.Combine(WikiDir, key + ".md");
			if (File.Exists(fact))
			{
				File.Delete(fact);
				removed++;
			}
			string model = Path.Combine(WikiDir, "_models", key + ".md");
			if (File.Exists(model))
			{
				File.Delete(model);
				removed++;
			}
			if (_index == null)
			{
				_index = LoadIndex();
			}
			int before = _index.Count;
			_index.RemoveAll(delegate(Entry e) { return string.Equals(e.Char, charKey, StringComparison.Ordinal); });
			if (_index.Count != before)
			{
				SaveIndex();
				removed++;
			}
			RebuildMemoryIndex(null);
			return removed > 0;
		}
		catch
		{
			return false;
		}
	}

	// ── 세션 종료 improve (cognee) — 사실 파일이 모델보다 새로워졌으면 Mental Model을 다시 만든다.
	internal static void ImproveOnSessionEnd(string charKey, Func<string, string, string> llm)
	{
		try
		{
			if (llm == null || string.IsNullOrEmpty(charKey))
			{
				return;
			}
			string key = PackLoader.SafeName(charKey);
			string fact = Path.Combine(WikiDir, key + ".md");
			if (!File.Exists(fact))
			{
				return;
			}
			string model = Path.Combine(WikiDir, "_models", key + ".md");
			if (File.Exists(model) && File.GetLastWriteTimeUtc(model) >= File.GetLastWriteTimeUtc(fact))
			{
				return; // 모델이 이미 최신
			}
			RefreshMentalModel(key, llm);
		}
		catch
		{
		}
	}

	// ── 초기 세팅 (백그라운드 스레드에서 호출) ────────────────────────────────────────────
	//   진행: Report(step, done, total, 상태줄) — IMGUI가 매 프레임 읽는다.
	//   취소: Cancel()이 true가 되면 다음 항목부터 멈춘다.
	//   요약 서버: llm = null이면 wiki 요약 단계를 건너뛴다(구조 세팅만). Func<시스템, 사용자, 응답>.
	internal static void RunSetup(Action<int, int, int, string> report, Func<bool> cancel, Func<string, string, string> llm, Action<string> log)
	{
		try
		{
			EnsureScaffold();
			report(1, 4, 4, "폴더·스키마 준비 완료");
			// 2/4 — 세션 파일 전체를 시간순으로 재색인 + 반복 승격 (기존 대화가 지침이 된다)
			List<string> files = new List<string>();
			string sess = Path.Combine(Paths.ConfigPath, "LOMChat", "sessions");
			if (Directory.Exists(sess))
			{
				files.AddRange(Directory.GetFiles(sess, "*.json"));
			}
			files.Sort(delegate(string a, string b) { return File.GetLastWriteTime(a).CompareTo(File.GetLastWriteTime(b)); });
			EnsureScaffold();
			_index = LoadIndex();
			int promoted = 0;
			for (int i = 0; i < files.Count; i++)
			{
				if (cancel != null && cancel())
				{
					return;
				}
				try
				{
					object root = Json.Parse(File.ReadAllText(files[i], Encoding.UTF8));
					if (root == null || !(Json.Get(root, "messages") is List<object> arr))
					{
						continue;
					}
					string charKey = Json.GetStr(root, "id") ?? string.Empty;
					for (int j = 0; j < arr.Count; j++)
					{
						if ((Json.GetStr(arr[j], "role") ?? string.Empty) == "user")
						{
							string note = OnUserMessage(Json.GetStr(arr[j], "content"), charKey, silent: true);
							if (note != null)
							{
								promoted++;
							}
						}
					}
				}
				catch
				{
				}
				report(2, i + 1, files.Count, "세션 재색인 " + (i + 1) + "/" + files.Count + " · 지침 승격 " + promoted + "건");
			}
			// 3/4 — wiki 요약 (서버가 있을 때만). 인물별 «가장 최근 대화»를 압축해 LLM에 보낸다.
			bool wiki = false;
			List<string> topics = new List<string>();
			if (llm != null && !cancelEverything(files, cancel))
			{
				wiki = true;
				Dictionary<string, string> latest = new Dictionary<string, string>(StringComparer.Ordinal);
				for (int i = 0; i < files.Count; i++)
				{
					try
					{
						string name = Path.GetFileNameWithoutExtension(files[i]);
						int sep = name.LastIndexOf("__", StringComparison.Ordinal);
						string key = ((sep >= 0) ? name.Substring(0, sep) : name);
						latest[key] = files[i]; // 시간순 정렬이라 마지막 것이 최신
					}
					catch
					{
					}
				}
				List<string> keys = new List<string>(latest.Keys);
				if (keys.Count > 24)
				{
					keys = keys.GetRange(keys.Count - 24, 24); // 최근 활동 인물 24명만 — 수 시간 초과 방지
				}
				for (int i = 0; i < keys.Count; i++)
				{
					if (cancel != null && cancel())
					{
						return;
					}
					try
					{
						string digest = BuildDigest(latest[keys[i]], 12000);
						if (string.IsNullOrEmpty(digest))
						{
							continue;
						}
						string answer = llm(L10n.T("mem.compile_sys"), digest);
						if (string.IsNullOrEmpty(answer))
						{
							continue;
						}
						string file = Path.Combine(WikiDir, PackLoader.SafeName(keys[i]) + ".md");
						StringBuilder sb = new StringBuilder();
						sb.Append("# ").Append(keys[i]).Append(" — ").Append(DateTime.Now.ToString("yyyy-MM-dd")).Append("\n");
						sb.Append(answer.Trim()).Append('\n');
						File.WriteAllText(file, sb.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
						topics.Add(file);
						report(3, i + 1, keys.Count, "기억 요약 " + (i + 1) + "/" + keys.Count + " · " + keys[i]);
					}
					catch
					{
					}
				}
				RebuildMemoryIndex(topics);
			}
			// 4/4 — 완료 표시
			try
			{
				File.WriteAllText(SetupStatePath, "done\t" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "\twiki=" + wiki + "\tpromoted=" + promoted + "\n", new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
			}
			catch
			{
			}
			report(4, 4, 4, "세팅 완료 — 지침 " + promoted + "건 승격, 기억 " + FactsText(100000).Length + "자");
			log("[기억] 초기 세팅 완료 — " + Root);
		}
		catch (Exception ex)
		{
			log("[기억] 초기 세팅 실패: " + ex.Message);
		}
	}

	private static bool cancelEverything(List<string> files, Func<bool> cancel)
	{
		return cancel != null && cancel();
	}

	private static void RebuildMemoryIndex(List<string> topics)
	{
		try
		{
			StringBuilder sb = new StringBuilder();
			sb.Append("# 장기 기억 색인\n# 각 줄 = «- 파일명: 한 줄 요약». 상세는 wiki 폴더의 주제 파일.\n");
			List<string> list = new List<string>(Directory.Exists(WikiDir) ? Directory.GetFiles(WikiDir, "*.md") : new string[0]);
			list.Sort();
			for (int i = 0; i < list.Count; i++)
			{
				try
				{
					if (string.Equals(Path.GetFileName(list[i]), "MEMORY.md", StringComparison.OrdinalIgnoreCase))
					{
						continue; // 색인 파일 자체는 색인에 넣지 않는다
					}
					string[] array = File.ReadAllLines(list[i], Encoding.UTF8);
					string line = null;
					foreach (string text in array)
					{
						if (text.StartsWith("#", StringComparison.Ordinal) || string.IsNullOrWhiteSpace(text))
						{
							continue;
						}
						line = Excerpt(text, 120);
						break;
					}
					sb.Append("- ").Append(Path.GetFileName(list[i])).Append(": ").Append(line ?? string.Empty).Append('\n');
				}
				catch
				{
				}
			}
			File.WriteAllText(MemoryIndexPath, sb.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
		}
		catch
		{
		}
	}

	// 인물 대화 압축 — 최근 메시지 위주로 cap자 안으로. 사용자 발화는 전부, 답변은 앞부분만.
	private static string BuildDigest(string file, int cap)
	{
		try
		{
			object root = Json.Parse(File.ReadAllText(file, Encoding.UTF8));
			if (root == null || !(Json.Get(root, "messages") is List<object> arr))
			{
				return null;
			}
			StringBuilder sb = new StringBuilder();
			int start = Math.Max(0, arr.Count - 80);
			for (int i = start; i < arr.Count; i++)
			{
				string role = Json.GetStr(arr[i], "role") ?? string.Empty;
				if (role == "system")
				{
					continue;
				}
				string text = Excerpt(Json.GetStr(arr[i], "content"), (role == "user") ? 400 : 200);
				if (text.Length == 0)
				{
					continue;
				}
				sb.Append((role == "user") ? "사용자: " : "답변: ").Append(text).Append('\n');
				if (sb.Length > cap)
				{
					break;
				}
			}
			return sb.ToString();
		}
		catch
		{
			return null;
		}
	}

	// 요약 서버 probe — 세팅 화면 «요약 단계» 진행 여부를 미리 안내할 때 쓴다(빠른 실패).
	internal static bool ProbeLlm(Func<string, string, string> llm)
	{
		try
		{
			return llm != null && !string.IsNullOrEmpty(llm("너는 기억 정리 보조다.", "ok 라고만 답해라."));
		}
		catch
		{
			return false;
		}
	}
}
