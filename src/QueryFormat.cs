using System;
using System.Collections.Generic;
using System.Text;

namespace LOMChat;

// [게임 자료 조회 결과]의 대사 히트 표시 규칙 — 2026-11-19 요구:
// · «어떤 단어로 걸렸는지» 명시([일치 '포도']) — 전 줄이 [해당]만 달고 있어 뭘 검색한 건지 몰랐던 문제.
// · 장면 관련성으로 히트를 **버리지 않는다**(포도 사건: 앞뒤 5줄에 맹선요가 없다는 이유로 포도 대사가 전부 삭제됨).
//   대신 inScene을 따로 알려 준다 — 호출 쪽이 «대화방 인물 장면»을 우선 채우고, 나머지는 max 3개까지
//   〔다른 자리 — 참고〕 라벨로 붙인다(남의 장면도 사실 정보로는 쓸모가 있다).
// 0.53.0(언어 전환) — 라벨은 L10n, 대사 본문·화자 이름은 TextSource로 각 언어로 해석한다(비한국어에 한글 섞임 방지).
internal static class QueryFormat
{
	// 하나의 대사 히트를 블록으로 만든다. inScene = 앞뒤 5줄 안에 대화방 인물이 말한 적이 있는 «그 방의 장면».
	// 관련성과 무관하게 블록은 항상 조립한다(pack/key 자체가 잘못된 경우만 false).
	internal static bool TryDialogueHit(PackLoader pack, string kw, string key, string cappedText, HashSet<string> sceneNames, HashSet<string> shownCtx, out string block, out bool inScene, Func<string, bool> seen = null)
	{
		block = null;
		inScene = false;
		if (pack == null || string.IsNullOrEmpty(key))
		{
			return false;
		}
		string who = pack.SpeakerOf(key);
		List<string[]> ctx = null;
		try
		{
			ctx = pack.ContextAround(key, 2);
		}
		catch
		{
		}
		StringBuilder sb = new StringBuilder();
		if (ctx == null || ctx.Count == 0)
		{
			// 인접 문맥이 없는 히트 — 그 대사 한 줄만. 화자가 대화방 인물인지로만 라벨을 달리한다.
			inScene = Relevant(who, sceneNames);
			sb.Append(L10n.F(inScene ? "qf.match" : "qf.other", kw));
			string whoLoc = LocalizeSpeaker(pack, key, who);
			if (whoLoc.Length > 0)
			{
				sb.Append('（').Append(whoLoc).Append('）');
			}
			sb.Append(cappedText).Append('\n');
			block = sb.ToString();
			return true;
		}
		for (int i = 0; i < ctx.Count && !inScene; i++)
		{
			if (Relevant(pack.SpeakerOf(ctx[i][0]), sceneNames))
			{
				inScene = true;
			}
		}
		string pos = pack.ScriptPosOf(key);
		sb.Append(L10n.F(inScene ? "qf.scene" : "qf.scene_other", pos, kw));
		for (int c = 0; c < ctx.Count; c++)
		{
			string ck = ctx[c][0];
			string cm = ctx[c][2];
			if (cm != "해당")
			{
				if (!shownCtx.Add(ck))
				{
					continue; // 바로 위 블록에서 이미 보여 준 줄
				}
			}
			if (seen != null && cm != "해당" && !seen(ck))
			{
				continue; // 스포일러 경계(0.57.9) — 아직 읽지 않은 [앞]/[뒤] 줄은 숨긴다
			}
			// 언어 전환 — 본문은 그 언어의 Story/<키>. 번역이 없는 «앞/뒤» 줄은 버린다(해당 줄은 호출 측이 이미 로컬라이즈해 넘긴다).
			string ct;
			if (cm == "해당")
			{
				ct = cappedText;
			}
			else if (Lang.Cur != Lang.Ko)
			{
				ct = TextSource.Get("Story/" + ck);
				if (string.IsNullOrEmpty(ct))
				{
					continue;
				}
			}
			else
			{
				ct = PackLoader.Unesc(ctx[c][1]);
			}
			if (cm != "해당" && ct.Length > 90)
			{
				ct = ct.Substring(0, 90) + "…";
			}
			string cw = ((cm == "해당") ? who : pack.SpeakerOf(ck));
			sb.Append("  [").Append(MarkerName(cm)).Append("] ");
			string cwLoc = LocalizeSpeaker(pack, ck, cw);
			if (cwLoc.Length > 0)
			{
				sb.Append('（').Append(cwLoc).Append('）');
			}
			sb.Append(ct).Append('\n');
		}
		shownCtx.Add(key); // «해당» 줄도 나중에 다른 블록의 [앞]/[뒤]로 재등장하지 않게
		block = sb.ToString();
		return true;
	}

	private static bool Relevant(string who, HashSet<string> sceneNames)
	{
		return !string.IsNullOrEmpty(who) && sceneNames != null && sceneNames.Contains(who);
	}

	// «그 장면이 지금 대화방 인물의 것인지» — 앞뒤 2줄 안에 방 인물이 한 번이라도 말하면 true.
	// TryDialogueHit의 inScene과 같은 기준(호출 쪽이 후보를 먼저 나눠 담게 쓸 수 있게 따로 뺐다).
	internal static bool InScene(PackLoader pack, string key, HashSet<string> sceneNames)
	{
		if (pack == null || string.IsNullOrEmpty(key))
		{
			return false;
		}
		if (Relevant(pack.SpeakerOf(key), sceneNames))
		{
			return true;
		}
		List<string[]> ctx = null;
		try
		{
			ctx = pack.ContextAround(key, 2);
		}
		catch
		{
		}
		if (ctx == null)
		{
			return false;
		}
		for (int i = 0; i < ctx.Count; i++)
		{
			if (Relevant(pack.SpeakerOf(ctx[i][0]), sceneNames))
			{
				return true;
			}
		}
		return false;
	}

	// «해당/앞/뒤» 표식(팩 데이터 값)을 현재 언어의 단어로 — 프롬프트 지시문(pb.hits_hint)과 같은 말을 쓴다.
	private static string MarkerName(string cm)
	{
		if (cm == "해당")
		{
			return L10n.T("qf.ctx_hit");
		}
		return (cm == "앞") ? L10n.T("qf.ctx_before") : L10n.T("qf.ctx_after");
	}

	// 화자 표시명 — 한국어 모드는 팩 이름 그대로. 그 외에는 인물 id로 Character/<id>를 해석(나레이션은 라벨).
	private static string LocalizeSpeaker(PackLoader pack, string key, string fallbackWho)
	{
		if (Lang.Cur == Lang.Ko)
		{
			return fallbackWho ?? string.Empty;
		}
		string id = null;
		try
		{
			id = pack.SpeakerIdOf(key);
		}
		catch
		{
		}
		if (id == "narrative")
		{
			return L10n.T("qf.narration");
		}
		if (!string.IsNullOrEmpty(id))
		{
			string n = TextSource.Get("Character/" + id);
			if (!string.IsNullOrEmpty(n))
			{
				return n;
			}
		}
		return fallbackWho ?? string.Empty;
	}
}
