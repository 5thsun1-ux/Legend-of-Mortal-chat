using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace LOMChat;

// AiPersona.Experiences가 만드는 [당신과 조활이 함께 겪은 일] / [당신이 전해 들은 일]을 같은 규칙으로 다시 계산한다.
// 커피모드는 게임 코드를 직접 참조해 세이브(PlayerStatManagerData.StoryKeyList)와 언어 테이블(LocalizationManager)을 읽지만,
// 이 모드는 게임 어셈블리를 참조하지 않으므로 GameProgress가 리플렉션으로 뽑아 온 «경험한 기록 키 목록»을 받아 계산한다.
// 규칙은 커피모드와 동일하게 맞췄다:
//   진행 순서 그대로(정렬 없음) · 같은 텍스트 중복 제거 · 항목당 160자 넘으면 자르고 …
//   함께 겪은 일 = 그 기록을 낸 스크립트에 이 인물의 대사가 한 줄이라도 있음
//   전해 들은 일 = 위 조건이 아니고 기록 글에 인물 이름이 나옴
//   상한 초과 시 앞 10개 + 최근 (상한-10)개만 남긴다(도입부와 최근 것을 함께).
// 두 가지 데이터 경로가 있다(없으면 다음으로):
//   ① 팩 파일(world/text.txt의 LegendInfo 글) — LomExtract가 뽑은 부분집합이라 일부 회차 기록이 빠져 있다.
//   ② LiveText(리플렉션으로 읽는 게임 언어 테이블) — 커피모드가 실제로 쓰는 원본이라 ①에 없는 기록도 여기서 나온다.
// 함께 겪은 일 판정은 «기록 키의 맨 앞 분절 조합이 그 인물 대사가 있는 스크립트와 일치»로 한다.
//   예: 기록 S2321_02_05_04_007 → S2321 / S2321_02 / S2321_02_05 / S2321_02_05_04 중 하나가 인물 스크립트면 성립.
//   (예전처럼 가장 긴 하나만 고르면 자식 스크립트(S2321_02_05_04)에 분산된 대사를 놓쳐 커피모드의 절반만 나왔다 — 2026-11-18 실측.)
internal sealed class StoryLog
{
	private const string LegendPrefix = "LegendInfo/";

	// 항목 한 줄의 최대 글자 수(AiPersona.Experiences의 160과 동일).
	internal const int ItemChars = 160;

	private readonly PackLoader _pack;

	// LegendInfo 기록 키 → 화면 텍스트(개행 포함). 팩 + 실시간 조회 결과를 함께 쌓는다.
	private Dictionary<string, string> _legend;

	// 팩에 없는 키를 게임 언어 테이블에서 즉석으로 읽는 함수(GameProgress.LegendText). 메인 스레드 호출만 허용.
	internal Func<string, string> LiveText;

	// 0.53.0(언어 전환) — 한국어 외 언어에서는 이 함수의 결과만 쓴다(LegendInfo/<키>를 그 언어로 해석).
	// 번역이 없으면 빈 문자열 → 그 기록은 목록에서 빠진다(프롬프트에 한글 섞임 방지). null이면 기존 경로(팩+LiveText).
	internal Func<string, string> Override;

	// 실시간 조회가 한 번이라도 성공했으면 true — 이후부터는 빈 결과를 «없는 기록»으로 확신한다.
	private bool _liveWorks;

	internal readonly List<string> Diag = new List<string>();

	internal StoryLog(PackLoader pack)
	{
		_pack = pack;
	}

	internal int RecordCount => (_legend != null) ? _legend.Count : 0;

	// progress(세이브의 경험 기록 키 목록, 오래된 순)를 그대로 훑어 두 목록을 만든다. 상한 0이면 그 목록은 비워 둔다.
	internal void Build(List<string> ids, List<string> names, List<string> progress, out List<string> with, out List<string> heard, int withCap, int heardCap)
	{
		with = new List<string>();
		heard = new List<string>();
		if (progress == null || progress.Count == 0 || (withCap <= 0 && heardCap <= 0))
		{
			return;
		}
		Dictionary<string, string> legend = Legend();
		HashSet<string> scripts = CharacterScripts(ids);
		List<string> list = new List<string>();
		List<string> list2 = new List<string>();
		HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);
		// 진단용(2026-11-19 — «경험한 일이 강릉에서 끊김» 조사): 텍스트 해결 출처와 목록 끝부분을 남긴다.
		int fromPack = 0;
		int fromLive = 0;
		int emptyKeys = 0;
		List<string> tailInfo = new List<string>();
		foreach (string key in progress)
		{
			bool live = false;
			string text = Text(key, legend, out live);
			if (text.Length == 0)
			{
				emptyKeys++;
			}
			else if (live)
			{
				fromLive++;
			}
			else
			{
				fromPack++;
			}
			if (tailInfo.Count > 8)
			{
				tailInfo.RemoveAt(0); // 마지막 8개만 — 돌돌 말아 유지
			}
			tailInfo.Add(key + "(" + ((text.Length == 0) ? "빈칸" : (live ? "실시간" : "팩")) + ")");
			if (text.Length == 0 || !seen.Add(text))
			{
				continue;
			}
			string item = ((text.Length > ItemChars) ? (text.Substring(0, ItemChars) + "…") : text);
			if (scripts.Count > 0 && WasPresent(key, scripts))
			{
				list.Add(item);
			}
			else if (Mentions(text, names))
			{
				list2.Add(item);
			}
		}
		Diag.Add("텍스트 해결 — 팩 " + fromPack + " · 실시간 " + fromLive + " · 빈칸 " + emptyKeys + " / 키 총 " + progress.Count);
		if (tailInfo.Count > 0)
		{
			Diag.Add("세이브 마지막 키들: " + string.Join(" ", tailInfo.ToArray()));
		}
		with = TrimCapped(list, withCap);
		heard = TrimCapped(list2, heardCap);
		if (list.Count > withCap || list2.Count > heardCap)
		{
			Diag.Add("상한 정리 — 함께 겪은 " + list.Count + "→" + with.Count + " · 전해 들은 " + list2.Count + "→" + heard.Count);
		}
	}

	// 기록 키의 분절 접두사 중 하나가 그 인물 대사가 있는 스크립트면 «그 자리에 있었던» 일이다.
	private static bool WasPresent(string key, HashSet<string> scripts)
	{
		if (scripts.Contains(key))
		{
			return true;
		}
		for (int i = 0; i < key.Length; i++)
		{
			if (key[i] == '_' && scripts.Contains(key.Substring(0, i)))
			{
				return true;
			}
		}
		return false;
	}

	// 기록 글: 먼저 팩 색인(이미 쌓인 것), 없으면 실시간 조회(성공 시 색인에 저장). 실패하면 빈 문자열.
	// fromLive — 이번 호출이 게임 언어 테이블 실시간 조회로 해결됐는지(진단 로그용; 색인 히트는 false).
	private string Text(string key, Dictionary<string, string> legend, out bool fromLive)
	{
		fromLive = false;
		if (Override != null)
		{
			// 언어 전환 모드 — 그 언어로 해결된 기록만 쓴다(없으면 이 기록은 생략).
			try
			{
				string o = Override(key);
				return (!string.IsNullOrEmpty(o)) ? o : string.Empty;
			}
			catch (Exception)
			{
				return string.Empty;
			}
		}
		string text;
		if (legend.TryGetValue(key, out text))
		{
			return text;
		}
		if (LiveText == null)
		{
			return string.Empty;
		}
		try
		{
			text = LiveText(key) ?? string.Empty;
		}
		catch (Exception)
		{
			return string.Empty;
		}
		if (text.Length > 0)
		{
			legend[key] = text;
			_liveWorks = true;
			fromLive = true;
		}
		else if (_liveWorks)
		{
			// 조회가 실제로 동작하는 상태에서 빈 값이면 «정말로 없는 기록»으로 보고 다시 묻지 않는다.
			// (아직 한 번도 성공한 적 없을 때는 게임 초기화 전일 수 있어 캐시하지 않고 다음에 다시 시도.)
			legend[key] = string.Empty;
		}
		return text;
	}

	// 0.57.5(«게임 안의 최근 이야기») — 키 하나로 기록 텍스트를 해결한다(Build와 동일 경로: 팩+실시간+Override).
	internal string Resolve(string key, out bool fromLive)
	{
		return Text(key, Legend(), out fromLive);
	}

	// 커피모드의 Trim(list, max): 초과하면 앞 10개 + 뒤 (max-10)개를 이어붙인다.
	internal static List<string> TrimCapped(List<string> list, int max)
	{
		if (max <= 0)
		{
			return new List<string>();
		}
		if (list.Count <= max)
		{
			return list;
		}
		int head = Math.Min(10, max);
		int tail = Math.Max(0, max - head);
		List<string> result = new List<string>(head + tail);
		result.AddRange(list.GetRange(0, head));
		if (tail > 0)
		{
			result.AddRange(list.GetRange(list.Count - tail, tail));
		}
		return result;
	}

	private static bool Mentions(string text, List<string> names)
	{
		if (names == null)
		{
			return false;
		}
		for (int i = 0; i < names.Count; i++)
		{
			if (!string.IsNullOrEmpty(names[i]) && text.IndexOf(names[i], StringComparison.Ordinal) >= 0)
			{
				return true;
			}
		}
		return false;
	}

	// 이 인물이 대사를 한 스크립트 집합(story/lines/<id>.txt 세 번째 칸). 커피모드의 ReadLines().Script 집합에 해당한다.
	private HashSet<string> CharacterScripts(List<string> ids)
	{
		HashSet<string> set = new HashSet<string>(StringComparer.Ordinal);
		if (ids == null)
		{
			return set;
		}
		for (int i = 0; i < ids.Count; i++)
		{
			List<string[]> lines = _pack.Lines(ids[i], 0);
			for (int j = 0; j < lines.Count; j++)
			{
				string[] row = lines[j];
				if (row.Length > 2 && !string.IsNullOrEmpty(row[2]))
				{
					set.Add(row[2]);
				}
			}
		}
		return set;
	}

	// world/text.txt에서 LegendInfo 행만 모아 키 → 텍스트. 세 번째 칸이 LegendInfo/<key>, 네 번째 칸부터 내용(탭 포함 글 보존).
	private Dictionary<string, string> Legend()
	{
		if (_legend != null)
		{
			return _legend;
		}
		_legend = new Dictionary<string, string>(StringComparer.Ordinal);
		string path = Path.Combine(_pack.Root, "world");
		string file = Path.Combine(path, "text.txt");
		if (!File.Exists(file))
		{
			file = Path.Combine(path, "text.tsv");
		}
		if (!File.Exists(file))
		{
			Diag.Add("world/text.txt 없음 — 기록은 실시간 조회(LiveText)로만 채움");
			return _legend;
		}
		try
		{
			using StreamReader streamReader = new StreamReader(file, Encoding.UTF8);
			string text;
			while ((text = streamReader.ReadLine()) != null)
			{
				if (text.Length == 0 || text[0] == '#')
				{
					continue;
				}
				int a = text.IndexOf('\t');
				if (a < 0)
				{
					continue;
				}
				int b = text.IndexOf('\t', a + 1);
				if (b < 0)
				{
					continue;
				}
				int c = text.IndexOf('\t', b + 1);
				if (c < 0)
				{
					continue;
				}
				string key = text.Substring(b + 1, c - b - 1);
				if (!key.StartsWith(LegendPrefix, StringComparison.Ordinal))
				{
					continue;
				}
				string body = text.Substring(c + 1);
				if (body.Length > 0)
				{
					_legend[key.Substring(LegendPrefix.Length)] = PackLoader.Unesc(body);
				}
			}
		}
		catch (Exception ex)
		{
			Diag.Add("LegendInfo 읽기 실패: " + ex.Message);
		}
		return _legend;
	}
}
