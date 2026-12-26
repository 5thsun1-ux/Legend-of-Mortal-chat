using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace LOMChat;

// «이 대사는 어떤 표정을 짓고 한 말인가»를 스토리 lua 스크립트에서 추적한다.
// 게임 lua는 말하는 사람의 초상을 say() 직전에 반드시 다시 올리는 패턴으로 돼 있다(2026-11-18 실측 — special831 대사 500건 전부 매핑, 코드 계보 표정 목록과 일치):
//   characters.LoadCharacterPortrait("special831", "angry1")
//   stage.showPortrait(characters.Get("special831"), characters.GetPortrait("special831", "angry1"))
//   say(luamanager.GetStoryText("D_S2321_02_05_04_017"))
// → say(…키) 바로 직전에 마지막으로 로드된 표정이 그 대사의 표정이다.
internal static class LineMoods
{
	// 말 줄(marker) 세 개만 구분한다: 초상 로드 두 종류 + 대사 키.
	private static readonly Regex Marker = new Regex("(LoadCharacterPortrait|GetPortrait)\\s*\\(|say\\s*\\(\\s*luamanager\\.GetStoryText\\s*\\(\\s*\"([^\"]+)\"", RegexOptions.Compiled);

	// 초상 로드 호출 인자의 따옴표 두 개 = (이름, 표정). 중첩된 characters.Get("x")는 첫 번째 따옴표 덩어리로 자연히 넘어간다.
	private static readonly Regex Quotes = new Regex("\"([^\"]*)\"", RegexOptions.Compiled);

	// scripts(이 인물이 대사를 낸 스크립트 이름 목록) → { 대사 키 : 표정 코드 }. lua가 없거나 읽기 실패한 파일은 조용히 건너뛴다.
	internal static Dictionary<string, string> MapForScripts(string packRoot, List<string> scripts)
	{
		Dictionary<string, string> map = new Dictionary<string, string>(StringComparer.Ordinal);
		if (packRoot == null || scripts == null)
		{
			return map;
		}
		for (int i = 0; i < scripts.Count; i++)
		{
			string name = scripts[i];
			if (string.IsNullOrEmpty(name) || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
			{
				continue;
			}
			ParseFile(Path.Combine(packRoot, Path.Combine("story", Path.Combine("lua", name + ".lua"))), map);
		}
		return map;
	}

	// 마커 순회 헬퍼(FavorLines용) — pos를 다음 마커 끝으로 전진시키며 매치를 돌려 준다. 없으면 실패 매치.
	internal static Match NextMarker(string src, ref int pos)
	{
		Match m = Marker.Match(src, pos);
		if (m.Success)
		{
			pos = m.Index + m.Length;
		}
		return m;
	}

	private static void ParseFile(string file, Dictionary<string, string> map)	{
		try
		{
			if (!File.Exists(file))
			{
				return;
			}
			string src = File.ReadAllText(file, Encoding.UTF8);
			string lastMood = string.Empty;
			int pos = 0;
			while (true)
			{
				Match m = Marker.Match(src, pos);
				if (!m.Success)
				{
					break;
				}
				if (m.Groups[2].Success)
				{
					if (lastMood.Length > 0)
					{
						map[m.Groups[2].Value] = lastMood;
					}
				}
				else
				{
					int len = Math.Min(200, src.Length - m.Index - m.Length);
					string args = src.Substring(m.Index + m.Length, len);
					MatchCollection q = Quotes.Matches(args);
					if (q.Count >= 2)
					{
						lastMood = q[1].Groups[1].Value;
					}
				}
				pos = m.Index + m.Length;
			}
		}
		catch (Exception)
		{
		}
	}

	// 표정별로 묶어 «표정마다 1개씩 기본 배정 + extra칸을 보유 대사 수 비례로 추가»한다.
	// · 총 개수 = (표정 종류 수) + extra — 예: 맹선요(표정 10종)에 extra 48이면 58개. 조활(52종)이면 100개.
	// · 표정 그룹(판정 밖·미매핑은 "" 그룹) 안에서 시간 순서를 유지한 채 등간격으로 집는다 → 매번 같은 결과(결정적).
	// · returned 행은 { key, text, script, 표정코드 }(4열). 표정을 모르면 3번째 이후 열이 빈 채로 나온다(예전 동작).
	// knownMoods: 이 인물이 실제로 가진 표정 코드(초상 목록). 주면 그 밖의 코드는 ""로 취급 — 답변에 못 쓰는 코드를 예시로 심지 않는다.
	internal static List<string[]> Sample(List<string[]> pool, Dictionary<string, string> moodOf, int extra, HashSet<string> knownMoods)
	{
		List<string[]> result = new List<string[]>();
		if (pool == null || pool.Count == 0 || extra < 0)
		{
			return result;
		}
		Dictionary<string, string> map = moodOf ?? new Dictionary<string, string>(StringComparer.Ordinal);
		bool anyMood = false;
		// 그룹화(출현 순 유지)
		Dictionary<string, List<string[]>> groups = new Dictionary<string, List<string[]>>(StringComparer.Ordinal);
		List<string> groupOrder = new List<string>();
		for (int i = 0; i < pool.Count; i++)
		{
			string[] row = pool[i];
			if (row == null || row.Length < 2 || row[1].Length == 0)
			{
				continue;
			}
			string mood = (row.Length > 0 && row[0] != null) ? GetVar(map, row[0]) : string.Empty;
			if (knownMoods != null && mood.Length > 0 && !knownMoods.Contains(mood))
			{
				mood = string.Empty;
			}
			if (mood.Length > 0)
			{
				anyMood = true;
			}
			List<string[]> g;
			if (!groups.TryGetValue(mood, out g))
			{
				g = new List<string[]>();
				groups[mood] = g;
				groupOrder.Add(mood);
			}
			g.Add(row);
		}
		if (!anyMood)
		{
			// 표정 정보를 하나도 못 얻었다면 예전처럼 앞쪽부터(extra개만큼).
			for (int i = 0; i < pool.Count && result.Count < extra; i++)
			{
				string[] row2 = pool[i];
				if (row2 != null && row2.Length >= 2 && row2[1].Length > 0)
				{
					result.Add(row2);
				}
			}
			return result;
		}
		// 배분 규칙: 표정마다 1개씩 기본 배정(전 표정 보장) 후, extra칸을 «대사 보유 수 비례»로 추가 —
		// 자기 보유 대비 가장 적게 뽑힌 표정부터 다음 한 칸을 받는다(가중 라운드로빈 = 비율 배분).
		// 순서는 항상 (보유 큰순 → «표정 없음» 마지막 → 이름순)라 매번 같은 결과가 나온다(결정적).
		List<string> cycle = new List<string>(groupOrder);
		cycle.Sort(delegate(string a, string b)
		{
			if ((a.Length == 0) != (b.Length == 0))
			{
				return a.Length == 0 ? 1 : -1;
			}
			int c = groups[b].Count.CompareTo(groups[a].Count);
			return c != 0 ? c : string.CompareOrdinal(a, b);
		});
		Dictionary<string, int> picked = new Dictionary<string, int>(StringComparer.Ordinal);
		int total = 0;
		for (int m0 = 0; m0 < cycle.Count; m0++)
		{
			picked[cycle[m0]] = 1;
			total++;
		}
		int target = total + extra;
		while (total < target)
		{
			string best = null;
			double bestRatio = double.MaxValue;
			int bestN = 0;
			for (int g2 = 0; g2 < cycle.Count; g2++)
			{
				string mood2 = cycle[g2];
				int n = groups[mood2].Count;
				int have = picked.TryGetValue(mood2, out int h) ? h : 0;
				if (have >= n)
				{
					continue; // 그 표정은 다 뽑음
				}
				double ratio = (double)have / n; // 자기 보유 대비 진행률 — 가장 뒤처진 표정이 다음 칸
				bool take = false;
				if (best == null || ratio < bestRatio - 1e-9)
				{
					take = true;
				}
				else if (ratio <= bestRatio + 1e-9)
				{
					take = (n > bestN || (n == bestN && string.CompareOrdinal(mood2, best) < 0));
				}
				if (take)
				{
					best = mood2;
					bestRatio = ratio;
					bestN = n;
				}
			}
			if (best == null)
			{
				break; // 풀 전체를 다 씀
			}
			picked[best]++;
			total++;
		}
		// 그룹 안 등간격 선택 — 시간 순서 유지. 출력은 (그룹 큰순 → 표정명), ""는 마지막.
		List<string> emitOrder = new List<string>(groupOrder);
		emitOrder.Sort(delegate(string a, string b)
		{
			if ((a.Length == 0) != (b.Length == 0))
			{
				return a.Length == 0 ? 1 : -1;
			}
			int c = groups[b].Count.CompareTo(groups[a].Count);
			return c != 0 ? c : string.CompareOrdinal(a, b);
		});
		for (int e = 0; e < emitOrder.Count; e++)
		{
			string mood3 = emitOrder[e];
			List<string[]> g3 = groups[mood3];
			int q = picked.TryGetValue(mood3, out int pq) ? pq : 0;
			for (int j = 0; j < q; j++)
			{
				int idx = (q <= 1) ? 0 : (int)((long)j * g3.Count / q);
				if (idx >= g3.Count)
				{
					idx = g3.Count - 1;
				}
				string[] src2 = g3[idx];
				result.Add(new string[4] { src2[0], src2[1], (src2.Length > 2) ? src2[2] : string.Empty, mood3 });
			}
		}
		return result;
	}

	// 표정별 «사용 가능한» 대사 수 요약(로그용): "normal 195 · angry1 102 · …" 큰것순.
	internal static string Describe(List<string[]> pool, Dictionary<string, string> moodOf)
	{
		if (pool == null || moodOf == null)
		{
			return "표정 정보 없음";
		}
		Dictionary<string, int> counts = new Dictionary<string, int>(StringComparer.Ordinal);
		int unmapped = 0;
		for (int i = 0; i < pool.Count; i++)
		{
			string[] row = pool[i];
			if (row == null || row.Length < 2)
			{
				continue;
			}
			string mood = GetVar(moodOf, row[0]);
			if (mood.Length == 0)
			{
				unmapped++;
				continue;
			}
			counts[mood] = counts.TryGetValue(mood, out int c) ? c + 1 : 1;
		}
		List<KeyValuePair<string, int>> list = new List<KeyValuePair<string, int>>(counts);
		list.Sort(delegate(KeyValuePair<string, int> a, KeyValuePair<string, int> b) { return b.Value.CompareTo(a.Value); });
		StringBuilder sb = new StringBuilder();
		for (int i = 0; i < list.Count && i < 14; i++)
		{
			if (sb.Length > 0)
			{
				sb.Append(" · ");
			}
			sb.Append(list[i].Key).Append(' ').Append(list[i].Value);
		}
		if (unmapped > 0)
		{
			if (sb.Length > 0)
			{
				sb.Append(" · ");
			}
			sb.Append("(표정 없음 ").Append(unmapped).Append(')');
		}
		return sb.ToString();
	}

	private static string GetVar(Dictionary<string, string> map, string key)
	{
		string v;
		return (key != null && map.TryGetValue(key, out v)) ? v : string.Empty;
	}
}
