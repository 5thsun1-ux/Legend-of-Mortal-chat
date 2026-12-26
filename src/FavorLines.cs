using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace LOMChat;

// 호감도 단계별 «실제 게임 대사» 추출(0.54.8) — 커피모드가 내보낸 조건 정의(StoryReview/conditions.json, 읽기 전용)에서
// «好感度_人物 需>=N» 게이트를 찾고, 그 스위치가 갈린 스크립트 lua(<키>.lua)의 then-절에서 이 인물이 초상 올린 직후의 say 키만 고른다.
// 결과 = { 호감값 N → 그 단계에 나온 그 인물 대사 키 목록(풀 순서) }. 표시 텍스트는 팩 풀(한국어 원문)이고, 다른 언어는 렌더 시 Story/<키>로 해석한다.
internal static class FavorLines
{
	private const int MaxLines = 12;      // 사용자 규칙: 호감도별 예시 대사 최대 12개
	private const int PerValue = 4;       // 한 단계에 최대 4개 — 여러 단계를 섞어 «지금까지의 결»이 보이게
	private const double TtlSec = 180.0;  // 인물별 캐시 수명(호감도는 천천히 변한다)

	// 「好感度_(人物)\s*(?:需)?\s*(?:>=|≥)\s*(\d+)」 — 커피모드 조건 문자열 실측 형식.
	private static readonly Regex FavorPat = new Regex("\u597D\u611F\u5EA6_([^\\s\"\\],;]+?)\\s*(?:\u9700)?\\s*(?:>=|\u2265)\\s*(\\d+)", RegexOptions.Compiled);

	private static readonly Dictionary<string, string> EmptyCnToId = new Dictionary<string, string>(StringComparer.Ordinal);

	private static double _condStamp = -1.0;
	// 진단용(0.55.1) — 최근 ForMember 호출이 어느 단계에서 줄었는지 한 줄로 남긴다(로그 표시).
	internal static string LastDiag = "(대기 중)";
	private static DateTime _condWrite = DateTime.MinValue;
	// 대본 이름(=story/lua/<이름>.lua) → { 한자 인물명 → 값 목록(오름차순·중복 제거) }
	private static readonly Dictionary<string, Dictionary<string, List<int>>> CondByScript = new Dictionary<string, Dictionary<string, List<int>>>(StringComparer.OrdinalIgnoreCase);

	// 스위치 키 → (lua 파일, then-절 시작 오프셋) 전역 색인(0.54.8 교정).
	// 게이트 키는 lua 파일 이름이 아니다 — 실측: 2201개 파일 중 파일명 일치 1건뿐. 커피모드 사다리 측정(cond_ladder.ps1)과 같이
	// 모든 lua를 훑어 Switch("<키>")가 처음 나온 파일을 그 키의 대본으로 본다(1회 스캔, 결과 캐시).
	private static Dictionary<string, Tuple<string, int>> _switchIndex;
	// 진단용 카운터(0.55.1) — 최근 ForMember에서 게이트 중 lua를 못 찾은 개수 / then-절에서 say를 찾은 개수.
	private static int _dbgNoLua;
	private static int _dbgSayFound;

	// 한자 인물명 → id 역색인. 팩 CnNames(enums/characters.tsv)가 1차, 없으면 RelationText의 집단 명부(실측 표기 그대로)로 보정.
	private static readonly Dictionary<string, Tuple<double, int, List<string>>> _cache = new Dictionary<string, Tuple<double, int, List<string>>>(StringComparer.Ordinal);

	// 한자 인물명 → id 역색인. 팩 CnNames(id→한자명)는 뒤집어 넣고, RelationText.MemberCnTable은 이미 «한자명→id» 표라 그대로 넣는다(0.55.1 교정).
	// (0.55.0까지는 MemberCnTable도 뒤집어서 넣어 {id→한자명} 오입력만 발생 — 조건부의 간체 표기 龙湘이 빠져 girl4 게이트 0이었음.
	//  characters.tsv가 전통자(龍湘)로만 잡아 주는 인물들은 우연히 살아남았다 — 虞小梅처럼 자형이 같은 인물만 정상 동작.)
	internal static Dictionary<string, string> BuildCnToId(PackLoader pack)
	{
		Dictionary<string, string> map = new Dictionary<string, string>(StringComparer.Ordinal);
		if (pack != null && pack.CnNames != null)
		{
			foreach (KeyValuePair<string, string> kv in pack.CnNames)
			{
				if (!string.IsNullOrEmpty(kv.Value) && !map.ContainsKey(kv.Value))
				{
					map[kv.Value] = kv.Key;
				}
			}
		}
		foreach (KeyValuePair<string, string> kv in RelationText.MemberCnTable())
		{
			if (!string.IsNullOrEmpty(kv.Key))
			{
				map[kv.Key] = kv.Value;
			}
		}
		return map;
	}

	private static void EnsureConditions()
	{
		try
		{
			string file = Path.Combine(BepInEx.Paths.PluginPath, "LOMAssistant", "StoryReview", "conditions.json");
			if (!File.Exists(file))
			{
				LastDiag = "조건 파일 없음: " + file;
				return;
			}
			DateTime w = File.GetLastWriteTimeUtc(file);
			if (w == _condWrite)
			{
				return; // 커피모드가 다시 쓰면 그 때만 재파싱
			}
			_condWrite = w;
			CondByScript.Clear();
			_cache.Clear();
			string raw = File.ReadAllText(file, Encoding.UTF8);
			// 항목 단위 파싱 — {"Switches":{"<대본이름>":["조건문", …], …}} 에서 「"키": [ … ]」 블록만 골라,
			// 그 안에서만 게이트를 읽는다. (값 문자열 사이사이에 키가 섞일 일이 없어 대본 귀속이 정확하다 — PS 실측으로 LastIndexOf 방식의 함정을 확인.)
			int total = 0;
			foreach (Match item in Regex.Matches(raw, "\"([^\"]+)\"\\s*:\\s*\\[[^\\]]*\\]"))
			{
				string script = item.Groups[1].Value;
				if (script.Length == 0 || script.IndexOf('/') >= 0 || script.IndexOf('\\') >= 0 || script.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
				{
					continue;
				}
				foreach (Match fm in FavorPat.Matches(item.Value))
				{
					string cn = fm.Groups[1].Value;
					int v;
					if (!int.TryParse(fm.Groups[2].Value, out v) || string.IsNullOrEmpty(cn))
					{
						continue;
					}
					total++;
					Dictionary<string, List<int>> byMember;
					if (!CondByScript.TryGetValue(script, out byMember))
					{
						byMember = new Dictionary<string, List<int>>(StringComparer.Ordinal);
						CondByScript[script] = byMember;
					}
					List<int> vals;
					if (!byMember.TryGetValue(cn, out vals))
					{
						vals = new List<int>();
						byMember[cn] = vals;
					}
					if (!vals.Contains(v))
					{
						vals.Add(v);
					}
				}
			}
			_condStamp = total;
			LastDiag = "조건 파싱: 게이트 " + total + "개 · 대본 " + CondByScript.Count + "편";
		}
		catch (Exception ex)
		{
			LastDiag = "조건 파싱 예외: " + ex.Message;
		}
	}

	// 이 인물이 «지금» 읽을 수 있는 호감도 단계 대사 — { 대사 키 } 최대 12개(높은 단계 우선, 단계당 4개, 풀 순서 유지).
	// 조건 정의·lua·풀 중 하나라도 없으면 빈 목록(그럴 땐 예시 블록만 내려간다).
	internal static List<string> ForMember(string packRoot, string id, int favor, PackLoader pack)
	{
		List<string> result = new List<string>();
		if (string.IsNullOrEmpty(packRoot) || string.IsNullOrEmpty(id) || favor < 0 || pack == null)
		{
			LastDiag = "입력 부적합(packRoot/id/favor/pack)";
			return result;
		}
		try
		{
			double now = Environment.TickCount / 1000.0;
			Tuple<double, int, List<string>> hit;
			if (_cache.TryGetValue(id, out hit) && now - hit.Item1 < TtlSec && hit.Item2 == favor)
			{
				return new List<string>(hit.Item3);
			}
			_dbgNoLua = 0;
			_dbgSayFound = 0;
			EnsureConditions();
			Dictionary<string, string> cnToId = BuildCnToId(pack);
			// 이 인물의 게이트: 대본 이름 → 값 목록
			List<KeyValuePair<string, int>> gates = new List<KeyValuePair<string, int>>(); // (대본=게이트 키, 값)
			foreach (KeyValuePair<string, Dictionary<string, List<int>>> sc in CondByScript)
			{
				foreach (KeyValuePair<string, List<int>> mm in sc.Value)
				{
					string mid;
					if (!cnToId.TryGetValue(mm.Key, out mid))
					{
						continue;
					}
					if (!SameMember(mid, id))
					{
						continue;
					}
					foreach (int v in mm.Value)
					{
						if (v <= favor)
						{
							gates.Add(new KeyValuePair<string, int>(sc.Key, v));
						}
					}
				}
			}
			if (gates.Count == 0)
			{
				LastDiag = "게이트 0 — 조건인물 " + cnToId.Count + "명 중 한자명 불일치? (cond=" + _condStamp + ")";
				_cache[id] = Tuple.Create(now, favor, result);
				return result;
			}
			// 값 내림차순 — 지금 호감도에 가장 가까운(최근의) 단계부터 채운다
			gates.Sort(delegate(KeyValuePair<string, int> a, KeyValuePair<string, int> b) { return b.Value.CompareTo(a.Value); });
			HashSet<string> poolKeys = new HashSet<string>(StringComparer.Ordinal);
			List<string[]> pool = pack.Lines(id, 0);
			if (pool == null || pool.Count == 0)
			{
				LastDiag = "게이트 " + gates.Count + "개 찾았으나 대사 풀 없음(id=" + id + ")";
				return result;
			}
			for (int i = 0; i < pool.Count; i++)
			{
				string[] row = pool[i];
				if (row != null && row.Length >= 2 && !string.IsNullOrEmpty(row[0]) && row[1].Length > 0)
				{
					poolKeys.Add(row[0]);
				}
			}
			HashSet<string> picked = new HashSet<string>(StringComparer.Ordinal);
			int curV = int.MinValue;
			int takenAtV = 0;
			for (int g = 0; g < gates.Count && result.Count < MaxLines; g++)
			{
				if (gates[g].Value != curV)
				{
					curV = gates[g].Value;
					takenAtV = 0;
				}
				if (takenAtV >= PerValue)
				{
					continue;
				}
				List<string> lines = LinesInGate(packRoot, gates[g].Key, id, poolKeys);
				for (int l = 0; l < lines.Count && result.Count < MaxLines && takenAtV < PerValue; l++)
				{
					if (picked.Add(lines[l]))
					{
						result.Add(lines[l]);
						takenAtV++;
					}
				}
			}
			// 뽑은 키는 아래에서 팩 풀의 원순서(극 중 시간 순)로 배치한다 — 앞뒤 뒤섞인 예시가 톤을 흐리지 않게.
			List<string> ordered = OrderByPool(pack, id, result);
			EnsureSwitchIndex(packRoot);
			LastDiag = "게이트 " + gates.Count + "개 · 스위치 색인 " + _switchIndex.Count + "키 · 후보 " + result.Count + " → 풀 순서 " + ordered.Count + " · lua미스 " + _dbgNoLua + " · say히트 " + _dbgSayFound;
			_cache[id] = Tuple.Create(now, favor, ordered);
			return new List<string>(ordered);
		}
		catch (Exception ex)
		{
			LastDiag = "ForMember 예외: " + ex.Message;
			return result;
		}
	}

	private static bool SameMember(string mappedId, string id)
	{
		if (string.IsNullOrEmpty(mappedId) || string.IsNullOrEmpty(id))
		{
			return false;
		}
		if (string.Equals(mappedId, id, StringComparison.OrdinalIgnoreCase))
		{
			return true;
		}
		// girl2_3_1 같은 상태 변종은 기본 id(girl2)와 같은 인물 눈금
		return mappedId.StartsWith(id + "_", StringComparison.OrdinalIgnoreCase);
	}

	// pack/story/lua 전체를 1회 훑어 Switch("<키>") → (파일, 직후 오프셋) 색인을 만든다(게이트 키 ≠ 파일명, 실측).
	private static void EnsureSwitchIndex(string packRoot)
	{
		if (_switchIndex != null)
		{
			return;
		}
		Dictionary<string, Tuple<string, int>> map = new Dictionary<string, Tuple<string, int>>(StringComparer.Ordinal);
		try
		{
			string dir = Path.Combine(packRoot, Path.Combine("story", "lua"));
			if (Directory.Exists(dir))
			{
				string[] files = Directory.GetFiles(dir, "*.lua");
				for (int i = 0; i < files.Length; i++)
				{
					try
					{
						string src = File.ReadAllText(files[i], Encoding.UTF8);
						if (src.IndexOf("Switch(", StringComparison.Ordinal) < 0)
						{
							continue;
						}
						foreach (Match m in Regex.Matches(src, "Switch\\(\"([^\"]+)\"\\)"))
						{
							if (!map.ContainsKey(m.Groups[1].Value))
							{
								map[m.Groups[1].Value] = Tuple.Create(files[i], m.Index + m.Length);
							}
						}
					}
					catch (Exception)
					{
					}
				}
			}
		}
		catch (Exception)
		{
		}
		_switchIndex = map;
	}

	// 게이트 키(스위치 이름)의 then-절을 찾아, 그 안에서 이 인물이 초상 올린 직후의 say 키 목록을 반환.
	private static List<string> LinesInGate(string packRoot, string gateKey, string id, HashSet<string> poolKeys)
	{
		List<string> lines = new List<string>();
		EnsureSwitchIndex(packRoot);
		Tuple<string, int> loc;
		if (!_switchIndex.TryGetValue(gateKey, out loc))
		{
			_dbgNoLua++; // 게이트 키를 Switch("…")로 가진 lua를 전체 색인에서 못 만남
			return lines;
		}
		string src;
		try
		{
			src = File.ReadAllText(loc.Item1, Encoding.UTF8);
		}
		catch (Exception)
		{
			_dbgNoLua++; // 파일은 있는데 읽기 실패
			return lines;
		}
		int startIdx = loc.Item2;
		if (startIdx >= src.Length)
		{
			return lines;
		}
		int len = Math.Min(4000, src.Length - startIdx);
		string seg = src.Substring(startIdx, len);
		int cut = seg.IndexOf("elseif switch", StringComparison.Ordinal);
		if (cut > 200)
		{
			seg = seg.Substring(0, cut);
		}
		// then-절 안에서 초상(id 또는 id_접두 변종)이 올라간 직후의 say 키만 화자 대사로 본다(LineMoods와 같은 전제).
		bool portraitMine = false;
		int pos = 0;
		while (true)
		{
			Match m = LineMoods.NextMarker(seg, ref pos);
			if (m == null || !m.Success)
			{
				break;
			}
			if (m.Groups[2].Success)
			{
				string key = m.Groups[2].Value;
				if (portraitMine && poolKeys.Contains(key))
				{
					_dbgSayFound++;
					lines.Add(key);
				}
			}
			else
			{
				int argLen = Math.Min(200, seg.Length - m.Index - m.Length);
				string args = seg.Substring(m.Index + m.Length, argLen);
				Match q1 = Regex.Match(args, "\"([^\"]*)\"");
				if (q1.Success)
				{
					portraitMine = SameMember(q1.Groups[1].Value, id);
				}
			}
		}
		return lines;
	}

	// 뽑은 키를 팩 풀의 원순서로 다시 놓는다(시간 순 유지·결정적).
	private static List<string> OrderByPool(PackLoader pack, string id, List<string> keys)
	{
		List<string> ordered = new List<string>();
		HashSet<string> want = new HashSet<string>(keys, StringComparer.Ordinal);
		List<string[]> pool = pack.Lines(id, 0);
		for (int i = 0; i < pool.Count; i++)
		{
			string[] row = pool[i];
			if (row != null && row.Length >= 1 && want.Contains(row[0]))
			{
				ordered.Add(row[0]);
			}
		}
		return ordered;
	}

	internal static string SourceStatus()
	{
		if (_condStamp < 0)
		{
			EnsureConditions();
		}
		return (_condStamp < 0) ? "조건 정의 없음" : ("조건 게이트 " + (int)_condStamp + "개");
	}
}
