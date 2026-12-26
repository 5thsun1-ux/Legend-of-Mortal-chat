using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;

namespace LOMChat;

// 0.60.13 — 말투 사전(원문 대본 전수 실측) 리더. 원장은 오프라인 작업장(`Documents\LOM_Mod_Workspace\말투사전`)에서
// 만들어 `pack\style\style_ko.tsv`로 동기화된다(카드 사람이 읽는 원장, tsv는 게임용 사본).
// 0.60.20 — DLL 단품 배포: pack\style 파일이 없으면 DLL에 내장된 사본(lomchat_build\data\style\ 원본)을 쓴다.
//   편집은 pack\style\*.tsv에 파일을 넣으면 내장본보다 우선한다(게임 원본 텍스트가 아닌 저자 분석 집계).
// «말투 교정» ②③ 통과·④나레이션·«소설 작성»에서 즉석 광물(StyleRules 스트라이드)보다 먼저 이것을 쓴다 —
// 0.60.14 — v2 사전: 병합 폐지 418화자(단역 이름 중복 → id 정확일치 우선), «부름»(아활→조활류) 12열 추가.
// 0.60.15 — «불림»(그 인물이 남에게 불리는 말 — 조활: 사제·사형·오라버니·아활…) 13열 추가. 말투 판정의 핵심.
// 사전에 없거나 한국어 외 언어면 빈 문자열(기존 즉석 광물이 잇는다).
// tsv 열: 순위 id 이름 ds 자칭고유 자칭보편 어미상위 존댓말 금지어미 평균길이 질문률 감탄률 부름 불림
// 사전 파일(0.60.17 — 다국어): UI 언어별로 pack\style\style_{ko,ja,zh_cn,zh_tw}.tsv를 읽는다.
// 생성: 말투사전\tool\style_dict_ml.py [ja|zhs|zht] — 한국어 사전의 화자 분할·병합·노트를 재사용하고 본문만 lean 키 조인.
// tsv 열: 순위 id 이름 ds 자칭고유 자칭보편 어미상위 존댓말 금지어미 평균길이 질문률 감탄률 부름 불림
internal static class StyleDict
{
	private static Dictionary<string, string[]> _byName;
	private static Dictionary<string, string[]> _byId;

	private static string _loadedPath;

	private static string FileIn(string packRoot)
	{
		string f = "style_ko.tsv";
		if (Lang.Cur == Lang.Ja)
		{
			f = "style_ja.tsv";
		}
		else if (Lang.Cur == Lang.ZhCn)
		{
			f = "style_zh_cn.tsv";
		}
		else if (Lang.Cur == Lang.ZhTw)
		{
			f = "style_zh_tw.tsv";
		}
		return Path.Combine(packRoot ?? string.Empty, Path.Combine("style", f));
	}

	private static void ParseLines(string[] ls, Dictionary<string, string[]> map, Dictionary<string, string[]> mapId)
	{
		for (int i = 1; i < ls.Length; i++) // 0행=헤더
		{
			string l = (ls[i] ?? string.Empty).Trim();
			if (l.Length == 0)
			{
				continue;
			}
			string[] c = l.Split('\t');
			if (c.Length < 9)
			{
				continue;
			}
			string name = (c[2] ?? string.Empty).Trim();
			string id = (c[1] ?? string.Empty).Trim();
			if (name.Length > 0 && !map.ContainsKey(name))
			{
				map[name] = c; // 이름은 첫 행(단역 «당문 제자» 22장 등 중복 — id 조회가 우선)
			}
			if (id.Length > 0 && !mapId.ContainsKey(id))
			{
				mapId[id] = c;
			}
		}
	}

	private static void Ensure(string packRoot)
	{
		string p = FileIn(packRoot);
		if (_byName != null && string.Equals(_loadedPath, p, StringComparison.Ordinal))
		{
			return;
		}
		Dictionary<string, string[]> map = new Dictionary<string, string[]>(StringComparer.Ordinal);
		Dictionary<string, string[]> mapId = new Dictionary<string, string[]>(StringComparer.Ordinal);
		try
		{
			if (File.Exists(p))
			{
				ParseLines(File.ReadAllLines(p, Encoding.UTF8), map, mapId);
			}
			else
			{
				// 내장 사본: data\style\style_<lang>.tsv (빌드 시 /resource 로 포함)
				string resName = "LOMChat." + Path.GetFileName(p);
				using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream(resName))
				{
					if (s != null)
					{
						using (var rdr = new StreamReader(s, Encoding.UTF8))
						{
							ParseLines(rdr.ReadToEnd().Split('\n'), map, mapId);
						}
					}
				}
			}
		}
		catch
		{
		}
		_byName = map;
		_byId = mapId;
		_loadedPath = p;
	}

	// 조회 순서: id 정확일치 → 이름 → id 접두(girl5_9→girl5). v2 사전은 병합이 없어 단역 이름이 중복되므로 id 우선.
	internal static string[] Row(string packRoot, string name, string id)
	{
		Ensure(packRoot);
		if (_byId == null || _byId.Count == 0)
		{
			return null;
		}
		string[] c = null;
		string tid = (id ?? string.Empty).Trim();
		if (tid.Length > 0)
		{
			_byId.TryGetValue(tid, out c);
		}
		if (c == null && !string.IsNullOrEmpty(name))
		{
			_byName.TryGetValue((name ?? string.Empty).Trim(), out c);
		}
		if (c == null && tid.Length > 0)
		{
			string baseId = tid;
			int u = baseId.IndexOf('_');
			if (u > 0)
			{
				baseId = baseId.Substring(0, u);
			}
			if (baseId.Length > 0 && baseId != tid)
			{
				_byId.TryGetValue(baseId, out c);
			}
		}
		return c;
	}

	internal static string Block(string packRoot, string name, string id)
	{
		string[] c = Row(packRoot, name, id);
		if (c == null)
		{
			return string.Empty;
		}
		StringBuilder sb = new StringBuilder();
		sb.Append(L10n.T("pb.dict_hdr").Replace("{0}", (c[3] ?? string.Empty).Trim())).Append('\n');
		if (!string.IsNullOrEmpty((c[4] ?? string.Empty).Trim()))
		{
			sb.Append(L10n.T("pb.dict_self_u")).Append(c[4].Trim()).Append('\n');
		}
		if (!string.IsNullOrEmpty((c[5] ?? string.Empty).Trim()))
		{
			sb.Append(L10n.T("pb.dict_self_c")).Append(c[5].Trim()).Append('\n');
		}
		if (!string.IsNullOrEmpty((c[6] ?? string.Empty).Trim()))
		{
			sb.Append(L10n.T("pb.dict_tails")).Append(c[6].Trim()).Append('\n');
		}
		if (!string.IsNullOrEmpty((c[7] ?? string.Empty).Trim()))
		{
			sb.Append(L10n.T("pb.dict_reg")).Append(c[7].Trim()).Append('\n');
		}
		if (!string.IsNullOrEmpty((c[8] ?? string.Empty).Trim()))
		{
			sb.Append(L10n.T("pb.dict_forbid")).Append(c[8].Trim()).Append('\n');
		}
		if (c.Length > 12 && !string.IsNullOrEmpty((c[12] ?? string.Empty).Trim()))
		{
			sb.Append(L10n.T("pb.dict_calls")).Append(c[12].Trim()).Append('\n');
		}
		if (c.Length > 13 && !string.IsNullOrEmpty((c[13] ?? string.Empty).Trim()))
		{
			sb.Append(L10n.T("pb.dict_called")).Append(c[13].Trim()).Append('\n');
		}
		return sb.ToString();
	}
}
