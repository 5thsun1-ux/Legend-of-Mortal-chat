using System;
using System.Collections.Generic;
using System.Text;

namespace LOMChat;

internal static class PromptBuilder
{
	internal const int DataAll = 0;

	internal const int DataNow = 1;

	internal const int DataNone = 2;

	internal const int ExplainDirect = 0;

	internal const int ExplainIndirect = 1;

	private static string DataRule(int scope)
	{
		if (scope != 1)
		{
			return string.Empty;
		}
		return L10n.T("dr.now");
	}

	private static string ExplainRule(int explain)
	{
		if (explain != 1)
		{
			return string.Empty;
		}
		return L10n.T("ex.indirect");
	}

	private static string SpoilerRule(int level)
	{
		if (level >= 2)
		{
			return string.Empty;
		}
		if (level == 1)
		{
			return L10n.T("sp.exp");
		}
		return L10n.T("sp.dir");
	}

	private static string SecretaryRule()
	{
		return L10n.T("sec.rules");
	}

	private static string RoleplayRule()
	{
		return L10n.T("rp.rules");
	}

	internal static string System(PersonaCard card, List<string[]> lines, List<string[]> worldHits, string userName, int maxExamples, int legacySpoiler)
	{
		PromptOptions promptOptions = new PromptOptions();
		promptOptions.Examples = maxExamples;
		promptOptions.UserName = userName;
		switch (legacySpoiler)
		{
		case 1:
			promptOptions.DataScope = 1;
			break;
		case 2:
			promptOptions.Explain = 1;
			break;
		case 3:
			promptOptions.DataScope = 2;
			break;
		}
		return System(card, lines, worldHits, userName, promptOptions);
	}

	internal static string System(PersonaCard card, List<string[]> lines, List<string[]> worldHits, string userName, int maxExamples)
	{
		PromptOptions promptOptions = new PromptOptions();
		promptOptions.Examples = maxExamples;
		promptOptions.UserName = userName;
		return System(card, lines, worldHits, userName, promptOptions);
	}

	internal static string System(PersonaCard card, List<string[]> lines, List<string[]> worldHits, string userName, int maxExamples, List<string[]> favorLines)
	{
		PromptOptions promptOptions = new PromptOptions();
		promptOptions.Examples = maxExamples;
		promptOptions.UserName = userName;
		promptOptions.FavorExampleKeys = favorLines;
		return System(card, lines, worldHits, userName, promptOptions);
	}

	// 0.58.16 — 방금 조립된 프롬프트의 블록별 글자 수 내역(사용자 요구: «목록과 평균 몇 자 나오는지 확인»)). ChatPlugin이 로그로 남긴다.
	internal static string LastBreakdown;

	// 예시 행의 4번째 칸 = lua에서 추적한 «그 대사를 할 때 지은 표정» 코드. 안전 문자만, 길이 제한.
	private static string MoodCode(string[] row)
	{
		if (row == null || row.Length <= 3 || string.IsNullOrEmpty(row[3]))
		{
			return string.Empty;
		}
		string code = row[3];
		StringBuilder sb = new StringBuilder(code.Length);
		for (int i = 0; i < code.Length && sb.Length < 24; i++)
		{
			char c = code[i];
			if ((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '_' || c == '-')
			{
				sb.Append(c);
			}
		}
		return sb.ToString();
	}

	// 혼합(플랫) 예시용 — 코드를 [mood: 코드] 접두자로 출력한다.
	private static string MoodPrefix(string[] row)
	{
		string code = MoodCode(row);
		return (code.Length == 0) ? string.Empty : ("[mood: " + code + "] ");
	}

	internal static string System(PersonaCard card, List<string[]> lines, List<string[]> worldHits, string userName, PromptOptions o)
	{
		if (o == null)
		{
			o = new PromptOptions();
		}
		bool flag = o.DataScope == 2;
		int tokenBudget = o.TokenBudget;
		string value = Nz(card.Name, card.Id);
		// 언어 전환(0.53.0) — 비한국어 모드에서는 인물 이름·칭호·인물지를 각 언어 게임 테이블(Character/·CharacterTitle/·CharacterIntroN/)에서 해석한다.
		string titleText = card.Title;
		List<string> introList = card.Intro;
		if (Lang.Cur != Lang.Ko && !string.IsNullOrEmpty(card.Id))
		{
			string locName = TextSource.Get("Character/" + card.Id);
			if (!string.IsNullOrEmpty(locName))
			{
				value = locName;
			}
			string nick = PackLoader.NicknameFor(card.Id);
			if (!string.IsNullOrEmpty(nick))
			{
				titleText = nick; // 사용자 지정 별호(언어별)가 게임 원자료 칭호보다 우선한다.
			}
			else
			{
				string locTitle = TextSource.Get("CharacterTitle/" + card.Id);
				if (!string.IsNullOrEmpty(locTitle) && !PackLoader.IsProdKeyword(locTitle))
				{
					titleText = locTitle;
				}
			}
			List<string> locIntro = new List<string>();
			for (int ci = 0; ci <= 4; ci++)
			{
				string p = TextSource.Get("CharacterIntro" + ci + "/" + card.Id);
				if (!string.IsNullOrEmpty(p))
				{
					locIntro.Add(p);
				}
			}
			if (locIntro.Count > 0)
			{
				introList = locIntro;
			}
		}
		string playerName2 = ResolvePlayerName(o.PlayerName);
		StringBuilder stringBuilder = new StringBuilder(900);
		StringBuilder stringBuilder2 = new StringBuilder(3000);
		StringBuilder stringBuilder3 = new StringBuilder(2000);
		StringBuilder stringBuilder4 = new StringBuilder(4000);
		stringBuilder.Append(L10n.F("pb.intro", value, string.IsNullOrEmpty(titleText) ? string.Empty : "(" + titleText + ")"));
		stringBuilder.Append(L10n.T("pb.langline"));
		string userLoc = ResolveUserName(o.UserName);
		stringBuilder.Append(L10n.F("pb.player", playerName2, string.IsNullOrEmpty(userLoc) ? string.Empty : "(" + userLoc + ")", Eul(playerName2)));
		if (!string.IsNullOrEmpty(card.Id))
		{
			stringBuilder.Append(L10n.F("pb.id", card.Id));
		}
		int num = EstimateTokens(stringBuilder.ToString());
		// 인물지 개방(0.54.3) — 게임 소셜 창이 열어 둔 만큼만 인물지를 넣는다(SocialStatPanel 규칙, GameProgress.IntroUnlockCount 참조).
		// 문단은 키를 게임과 동일하게 CharacterIntro1..k로 실시간 읽는다 — 팩 배열에는 게임이 안 보여주는 Intro0도 섞여 있어 위치 세기가 어긋난다. 읽기 실패 시 팩 목록을 개수만 잘라 대체한다.
		if (o.IntroUnlock >= 0)
		{
			List<string> gated = new List<string>();
			if (!string.IsNullOrEmpty(card.Id))
			{
				for (int gi = 1; gi <= o.IntroUnlock; gi++)
				{
					string gp = IntroFromGame(card.Id, gi);
					if (!string.IsNullOrEmpty(gp))
					{
						gated.Add(gp);
					}
				}
			}
			if (gated.Count > 0)
			{
				introList = gated;
			}
			else if (introList != null && introList.Count > 0)
			{
				// 팩 폴백 — 실시간 키 읽기가 모두 실패한 곳만 온다. 팩 배열은 Intro0부터 담길 수 있는데 게임은 Intro1..를 보여주므로,
				// 5개들이(Intro0~4 전부 보유)면 첫 문단(감춰진 Intro0)을 버리고 k개만 남긴다 — 100호감에서 진짜 4번째 문단이 빠지지 않게(0.54.6).
				int off = (introList.Count >= 5) ? 1 : 0;
				if (introList.Count - off > o.IntroUnlock)
				{
					introList = introList.GetRange(off, o.IntroUnlock);
				}
				else if (off > 0)
				{
					introList = introList.GetRange(off, introList.Count - off);
				}
			}
		}
		if (!flag)
		{
			if (introList != null && introList.Count > 0)
			{
				int num2 = 0;
				for (int i = 0; i < introList.Count; i++)
				{
					if (num2 >= o.IntroParas)
					{
						break;
					}
					string text2 = introList[i];
					if (!string.IsNullOrEmpty(text2))
					{
						text2 = Flat(text2);
						if (text2.Length > 6000)
						{
							text2 = text2.Substring(0, 6000) + "…";
						}
						int num3 = EstimateTokens(text2) + 2;
						if (tokenBudget > 0 && num + num3 > tokenBudget * 50 / 100)
						{
							break;
						}
						stringBuilder2.Append("- ").Append(text2).Append('\n');
						num += num3;
						num2++;
					}
				}
			}
			if (o.IntroUnlock >= 0)
			{
				stringBuilder2.Append((o.IntroUnlock == 0) ? L10n.T("pb.intro_unmet") : L10n.F("pb.intro_unlocked", o.IntroUnlock));
			}
		}
		int num4 = 0;
		bool anyMoodTags = false;
		List<string> toneLines = new List<string>(); // [말투] 규칙 추출용 — 렌더된 예시(지금 언어)를 그대로 수집(0.53.8)
		// «표정 사전» 단일 세션(2026-11-19 요구 1-4) — 예시를 표정 코드별로 모아 블록으로 렌더링한다.
		// «표정 먼저» 별도 호출은 폐지: 실측에서 선택 호출이 코드 대신 배역을 타서 대사를 출력했고(선택 실패),
		// 그마저 2세션이라 같은 자료를 두 번 읽는 중복이었다. 이제 한 세션에서 표정을 고르고 그 블록 어휘만 쓴다.
		List<string[]> dictPicked = null; // GroupMoodTone — 수집된 { 코드, 대사 }(코드는 빈 문자열 가능)
		if (!flag && lines != null && lines.Count > 0)
		{
			for (int j = 0; j < lines.Count; j++)
			{
				if (num4 >= o.Examples)
				{
					break;
				}
				string text3 = ((lines[j].Length <= 1) ? string.Empty : lines[j][1]);
				// 언어 전환 — 예시 대사를 각 언어의 Story/<키>로 해석. 번역 없으면 그 줄 버림(비한국어 프롬프트에 한글 섞임 방지).
				if (Lang.Cur != Lang.Ko && lines[j].Length > 0)
				{
					string locLine = TextSource.Get("Story/" + lines[j][0]);
					text3 = locLine ?? string.Empty;
				}
				if (!string.IsNullOrEmpty(text3))
				{
					text3 = Flat(text3);
					if (text3.Length > 400)
					{
						text3 = text3.Substring(0, 400) + "…";
					}
					int num5 = EstimateTokens(text3) + 3;
					if (tokenBudget > 0 && num + num5 > tokenBudget * 90 / 100)
					{
						break;
					}
					string moodCode = MoodCode(lines[j]);
					if (moodCode.Length > 0)
					{
						anyMoodTags = true;
					}
					toneLines.Add(text3);
					if (o.GroupMoodTone)
					{
						// 표정 사전 수집 — 렌더는 아래에서 «감정 예시(첫 12줄) + 비율별 추가(나머지)>로 나눈다(0.54.9).
						if (dictPicked == null)
						{
							dictPicked = new List<string[]>();
						}
						dictPicked.Add(new string[3] { moodCode, text3, (lines[j].Length > 0) ? lines[j][0] : string.Empty });
					}
					else
					{
						stringBuilder4.Append(num4 + 1).Append(". ").Append((moodCode.Length > 0) ? ("[mood: " + moodCode + "] ") : string.Empty).Append(text3)
							.Append('\n');
					}
					num += num5;
					num4++;
				}
			}
		}
		if (dictPicked != null && dictPicked.Count > 0)
		{
			// [감정 예시](0.54.9) — 표정 사전 샘플의 첫 12줄이 «감정 대사» 블록, 나머지는 «비율별 추가»로 라벨을 붙여 낸다.
			// 순서(0.55.0 교정) — Sample가 보유 그룹 큰순 묶음으로 출력해 앞 12줄만 자르면 한두 표정이 독차지했다.
			// 표정별로 한 줄씩 번갈아(라운드 로빈, 그룹 내 시간 순 유지) 먼저 뽑아 12줄 안의 표정 커버리지를 극대화한다.
			int emoCount = Math.Min(12, dictPicked.Count);
			List<string> moodSeq = new List<string>();
			Dictionary<string, List<int>> byMood = new Dictionary<string, List<int>>(StringComparer.Ordinal);
			for (int d0 = 0; d0 < dictPicked.Count; d0++)
			{
				string mc0 = dictPicked[d0][0];
				List<int> lst0;
				if (!byMood.TryGetValue(mc0, out lst0))
				{
					lst0 = new List<int>();
					byMood[mc0] = lst0;
					moodSeq.Add(mc0);
				}
				lst0.Add(d0);
			}
			int[] cursor = new int[moodSeq.Count];
			List<int> rrOrder = new List<int>(dictPicked.Count);
			bool adv = true;
			while (adv)
			{
				adv = false;
				for (int mi = 0; mi < moodSeq.Count; mi++)
				{
					List<int> lst1 = byMood[moodSeq[mi]];
					if (cursor[mi] < lst1.Count)
					{
						rrOrder.Add(lst1[cursor[mi]]);
						cursor[mi]++;
						adv = true;
					}
				}
			}
			HashSet<int> emoSet = new HashSet<int>();
			for (int e0 = 0; e0 < emoCount && e0 < rrOrder.Count; e0++)
			{
				emoSet.Add(rrOrder[e0]);
			}
			stringBuilder4.Append(L10n.F("pb.emotion_hdr", (emoCount < 12) ? L10n.F("pb.emotion_short", 12 - emoCount) : string.Empty, playerName2));
			// 사전 렌더링 — 코드별 블록. 줄 많은 표정 우선, 동률은 처음 나온 순서, 표정 미기록은 «평소 톤»로 맨 뒤. (12줄 집합 = emoSet)
			List<string[]> groups = new List<string[]>(); // { 코드, 개수, 첫 등장 순번 }
			for (int d = 0; d < dictPicked.Count; d++)
			{
				if (!emoSet.Contains(d))
				{
					continue;
				}
				string dc = dictPicked[d][0];
				int found = -1;
				for (int g2 = 0; g2 < groups.Count; g2++)
				{
					if (groups[g2][0] == dc)
					{
						found = g2;
						break;
					}
				}
				if (found < 0)
				{
					groups.Add(new string[3] { dc, "1", groups.Count.ToString() });
				}
				else
				{
					groups[found][1] = (int.Parse(groups[found][1]) + 1).ToString();
				}
			}
			groups.Sort(delegate(string[] x, string[] y)
			{
				if (x[0].Length == 0 && y[0].Length > 0)
				{
					return 1; // 표정 미기록은 맨 뒤
				}
				if (y[0].Length == 0 && x[0].Length > 0)
				{
					return -1;
				}
				int c = int.Parse(y[1]).CompareTo(int.Parse(x[1]));
				return (c != 0) ? c : int.Parse(x[2]).CompareTo(int.Parse(y[2]));
			});
			int gn = 0;
			for (int g = 0; g < groups.Count; g++)
			{
				stringBuilder4.Append("\n〔").Append((groups[g][0].Length > 0) ? groups[g][0] : L10n.T("pb.tone_default")).Append("〕\n");
				for (int d2 = 0; d2 < dictPicked.Count; d2++)
				{
					if (!emoSet.Contains(d2) || dictPicked[d2][0] != groups[g][0])
					{
						continue;
					}
					stringBuilder4.Append(gn + 1).Append(". ").Append(dictPicked[d2][1]).Append('\n');
					gn++;
				}
			}
			if (dictPicked.Count > emoCount)
			{
				stringBuilder4.Append(L10n.F("pb.emotion_extra_hdr", dictPicked.Count - emoCount));
				int ex = 0;
				for (int d3 = 0; d3 < dictPicked.Count; d3++)
				{
					if (emoSet.Contains(d3))
					{
						continue; // 감정 예시(라운드 로빈 12줄)에 들어간 줄은 여기서 다시 안 낸다
					}
					string mc = dictPicked[d3][0];
					string et = dictPicked[d3][1];
					if (Lang.Cur != Lang.Ko && dictPicked[d3].Length > 2 && dictPicked[d3][2].Length > 0)
					{
						// 언어 전환 — 키로 다시 해석(위 수집에서 이미 현재 언어지만, 안전: 어긋난 경우에만 교체)
						string alt = TextSource.Get("Story/" + dictPicked[d3][2]);
						if (!string.IsNullOrEmpty(alt))
						{
							et = Flat(alt);
						}
					}
					ex++;
					stringBuilder4.Append(ex).Append(". ").Append((mc.Length > 0) ? ("[mood: " + mc + "] ") : string.Empty).Append(et).Append('\n');
				}
			}
		}
		// [호감도 단계의 실제 대사](0.54.8) — 지금 호감도로 이미 열린 이벤트에서 이 인물이 실제로 한 말(최대 12).
		// 예시 블록과 같은 언어 규칙(0.55.0 교정): 한국어는 팩 원문(TextSource.Ko는 항상 null이라 번역 조회만 가면 전 줄 드롭됐음),
		// 비한국어는 Story/<키>로 해석하고 번역 없으면 그 줄 버림(슬롯 혼입 방지). 그대로 복사는 금지 지시를 덧붙인다.
		if (!flag && o.FavorExampleKeys != null && o.FavorExampleKeys.Count > 0)
		{
			List<string> favorRendered = new List<string>();
			for (int f2 = 0; f2 < o.FavorExampleKeys.Count && favorRendered.Count < 12; f2++)
			{
				string[] pair = o.FavorExampleKeys[f2];
				if (pair == null || pair.Length < 2)
				{
					continue;
				}
				string ft = pair[1] ?? string.Empty;
				if (Lang.Cur != Lang.Ko)
				{
					string locLine = TextSource.Get("Story/" + pair[0]);
					ft = locLine ?? string.Empty; // 번역 없는 줄은 버린다(한국어 슬롯 혼입 방지와 같은 규칙)
				}
				if (string.IsNullOrEmpty(ft))
				{
					continue;
				}
				ft = Flat(ft);
				if (ft.Length > 400)
				{
					ft = ft.Substring(0, 400) + "…";
				}
				favorRendered.Add(ft);
			}
			if (favorRendered.Count > 0)
			{
				stringBuilder4.Append(L10n.F("pb.favor_hdr", (!string.IsNullOrEmpty(o.RelationHeadline)) ? o.RelationHeadline + "\n" : string.Empty));
				for (int f3 = 0; f3 < favorRendered.Count; f3++)
				{
					stringBuilder4.Append(f3 + 1).Append(". ").Append(favorRendered[f3]).Append('\n');
				}
				stringBuilder4.Append(L10n.T("pb.favor_note"));
			}
		}
		// [공략 진행 — 이벤트 플래그](0.56.0) — 히로인 세이브 체크리스트(FlagTable + GameProgress.TryFlagState).
		// ✓는 이미 겪은 일, ✗는 아직 안 일어난 일 — 스포일러 단계 2에서만 ✗를 보여 주고(1 이하에서는 ✓만), 0이면 블록 전체를 뺀다.
		// 표시 이름은 FlagTable이 현재 언어로 골라 낸 것이라 여기서는 번역 조회가 필요 없고, 값 판정 불가 줄은 애초에 채우지 않는다.
		if (!flag && o.FlagRows != null && o.FlagRows.Count > 0 && o.SpoilerLevel >= 1)
		{
			List<string> flagDone = new List<string>();
			List<string> flagTodo = new List<string>();
			for (int f4 = 0; f4 < o.FlagRows.Count; f4++)
			{
				string[] fr = o.FlagRows[f4];
				if (fr == null || fr.Length < 3 || string.IsNullOrEmpty(fr[0]))
				{
					continue;
				}
				int fst;
				if (!int.TryParse(fr[2], out fst))
				{
					continue; // 값을 못 읽은 코드는 추측하지 않고 줄 자체를 버린다
				}
				string fline = "- " + ((fst != 0) ? "✓ " : "✗ ") + fr[0] + ((fst > 1 || fst < -1) ? L10n.F("pb.flags_val", fst) : string.Empty) + " (" + fr[1] + ")";
				if (fst != 0)
				{
					flagDone.Add(fline);
				}
				else
				{
					flagTodo.Add(fline);
				}
			}
			List<string> flagLines = new List<string>();
			int fhidden = 0;
			for (int fd = 0; fd < flagDone.Count; fd++)
			{
				if (flagLines.Count < 40)
				{
					flagLines.Add(flagDone[fd]);
				}
				else
				{
					fhidden++;
				}
			}
			if (o.SpoilerLevel >= 2)
			{
				int ftodoCap = Math.Min(10, Math.Max(0, 50 - flagLines.Count)); // 0.57.0 — 전역 플래그 확장으로 ✓40·✗10 확대
				for (int ft = 0; ft < flagTodo.Count; ft++)
				{
					if (ft < ftodoCap)
					{
						flagLines.Add(flagTodo[ft]);
					}
					else
					{
						fhidden++;
					}
				}
			}
			else
			{
				fhidden += flagTodo.Count;
			}
			if (flagLines.Count > 0)
			{
				stringBuilder4.Append(L10n.F("pb.flags_hdr", value));
				for (int fl = 0; fl < flagLines.Count; fl++)
				{
					stringBuilder4.Append(flagLines[fl]).Append('\n');
				}
				if (fhidden > 0)
				{
					stringBuilder4.Append(L10n.F("pb.flags_more", fhidden));
				}
				stringBuilder4.Append(L10n.T("pb.flags_note"));
			}
		}
		if (!flag && worldHits != null && worldHits.Count > 0)
		{
			int num6 = 0;
			HashSet<string> hashSet = new HashSet<string>(StringComparer.Ordinal);
			for (int k = 0; k < worldHits.Count; k++)
			{
				if (num6 >= o.WorldRows)
				{
					break;
				}
				string[] array = worldHits[k];
				if (array.Length < 4 || string.IsNullOrEmpty(array[3]))
				{
					continue;
				}
				// 언어 전환 — world 행의 세 번째 칸은 게임 언어 테이블 키(LeanKey). 비한국어에서는 그 텍스트로 해석하고 없으면 건너뛴다.
				string text4 = Flat((Lang.Cur != Lang.Ko) ? (TextSource.Get(array[2]) ?? string.Empty) : array[3]);
				if (text4.Length >= 20 && hashSet.Add(text4) && (hashSet.Count <= 1 || !IsMostlyIntro(text4, stringBuilder2)))
				{
					if (text4.Length > o.WorldChars)
					{
						text4 = text4.Substring(0, o.WorldChars) + "…";
					}
					int num7 = EstimateTokens(text4) + 4;
					if (tokenBudget > 0 && num + num7 > tokenBudget)
					{
						break;
					}
					stringBuilder3.Append("- ").Append(array[1]).Append(" (")
						.Append(array[0])
						.Append("): ")
						.Append(text4)
						.Append('\n');
					num += num7;
					num6++;
				}
			}
		}
		int szCard = stringBuilder.Length;   // 0.58.16 블록 실측용 — 합쳐 쓰기 직전의 조각 크기들
		int szIntro2 = stringBuilder2.Length;
		StringBuilder stringBuilder5 = new StringBuilder(stringBuilder.Length + stringBuilder2.Length + stringBuilder3.Length + stringBuilder4.Length + 1200);
		stringBuilder5.Append(stringBuilder);
		if (stringBuilder2.Length > 0)
		{
			stringBuilder5.Append(L10n.T("pb.intro_hdr"));
			stringBuilder5.Append(L10n.T("pb.intro_note"));
			stringBuilder5.Append(stringBuilder2);
		}
		// [성격과 버릇]·[호칭 규칙] (0.53.8) — 커피 애드온의 손글씨 보충 설정을 지금 언어 버전으로 주입.
		// 커피는 UI 언어와 무관하게 중국어 원문을 넣어 답변 혼언의 원인이 됐고, 여기서는 단일 언어 계약에 따라 표의 현재 언어만 쓴다.
		// 사용자가 [인물 참고] 칸(PersonaNote)에 직접 적었다면 그쪽이 우선 — 내장 표는 건너뛴다.
		string pTraits = string.IsNullOrEmpty(o.PersonaNote) ? PersonaSupplement.Traits(card.Id) : null;
		if (!string.IsNullOrEmpty(pTraits))
		{
			stringBuilder5.Append(L10n.T("pb.trait_hdr"));
			stringBuilder5.Append(L10n.T("pb.trait_note"));
			stringBuilder5.Append(pTraits.Trim()).Append('\n');
		}
		string pAddr = PersonaSupplement.Address(card.Id);
		if (!string.IsNullOrEmpty(pAddr))
		{
			stringBuilder5.Append(L10n.T("pb.addr_hdr"));
			stringBuilder5.Append(pAddr.Trim()).Append('\n');
		}
		if (!string.IsNullOrEmpty(o.PersonaNote))
		{
			stringBuilder5.Append(L10n.T("pb.note_hdr"));
			stringBuilder5.Append(L10n.T("pb.note_hint"));
			stringBuilder5.Append(o.PersonaNote.Trim()).Append('\n');
		}
		if (!string.IsNullOrEmpty(o.StoryNote))
		{
			stringBuilder5.Append(L10n.T("pb.story_hdr"));
			stringBuilder5.Append(L10n.T("pb.story_hint"));
			stringBuilder5.Append(o.StoryNote.Trim()).Append('\n');
		}
		int pNotes = stringBuilder5.Length; // 0.58.16 — 여기까지: 인물·인물지·성격·메모
		// 아래 두 칸은 커피모드의 [당신과 조활이 함께 겪은 일]/[당신이 전해 들은 일]에 대응한다(AiPersona.Experiences).
		// 커피모드는 이 목록에 토큰 예산을 적용하지 않으므로(항목 수·길이 상한만 존재) 여기서는 tokenBudget를 통과시킨다.
		string playerName = ResolvePlayerName(o.PlayerName);
		if (!flag && o.WithLog != null && o.WithLog.Count > 0)
		{
			stringBuilder5.Append(L10n.F("pb.with_hdr", playerName, Ga(playerName)));
			for (int m = 0; m < o.WithLog.Count; m++)
			{
				stringBuilder5.Append("- ").Append(o.WithLog[m]).Append('\n');
			}
		}
		if (!flag && o.HeardLog != null && o.HeardLog.Count > 0)
		{
			stringBuilder5.Append(L10n.F("pb.heard_hdr", playerName, Ga(playerName)));
			for (int n = 0; n < o.HeardLog.Count; n++)
			{
				stringBuilder5.Append("- ").Append(o.HeardLog[n]).Append('\n');
			}
		}
		// [관계와 수치] — 대화 직전 넣어 주던 «네가 조활에게 느끼는 호감도»·«심상»에 대응(RelationText).
		// 커피모드와 같은 원칙: 숫자를 말로 꺼내지 않고 태도·거리감에만 반영시킨다.
		if (!flag && o.RelationLines != null && o.RelationLines.Count > 0)
		{
			stringBuilder5.Append(L10n.F("pb.rel_hdr", playerName, Eul(playerName)));
			for (int rl = 0; rl < o.RelationLines.Count; rl++)
			{
				stringBuilder5.Append(o.RelationLines[rl]).Append('\n');
			}
		}
		int pLogs = stringBuilder5.Length; // 0.58.16 — 여기까지: 경험 기록·관계
		// (0.58.12) [최근 이야기]·[최근 대화]·[화자와의 최근 대화]는 프롬프트 제일 아래로 옮겼다 — «지금»에 가장 가까운 자료를 모델이 최우선으로 읽기 때문(사용자 요구).
		// [예전에 나눈 대화에서 찾은 말] — 세션에 남은 전체 대화 기록을 이번 질문어로 검색해 뽑은 원문 인용.
		// 커피모드처럼 오래된 대화를 요약으로 덮어쓰는 게 아니라, 지워지지 않고 쌓인 그대로 두고 필요한 부분만 다시 꺼내 봅니다.
		if (o.Recall != null && o.Recall.Count > 0)
		{
			stringBuilder5.Append(L10n.T("pb.recall_hdr"));
			for (int rc = 0; rc < o.Recall.Count; rc++)
			{
				stringBuilder5.Append(o.Recall[rc]).Append('\n');
			}
		}
		if (stringBuilder3.Length > 0)
		{
			stringBuilder5.Append(L10n.T("pb.world_hdr"));
			stringBuilder5.Append(stringBuilder3);
		}
		if (!string.IsNullOrEmpty(o.InternalHits))
		{
			stringBuilder5.Append(L10n.T("pb.hits_hdr"));
			stringBuilder5.Append(L10n.T("pb.hits_hint"));
			stringBuilder5.Append(o.InternalHits.Trim()).Append('\n');
		}
		if (!string.IsNullOrEmpty(o.WebHits))
		{
			stringBuilder5.Append(L10n.T("pb.web_hdr"));
			stringBuilder5.Append(L10n.T("pb.web_hint"));
			stringBuilder5.Append(o.WebHits.Trim()).Append('\n');
		}
		if (flag)
		{
			stringBuilder5.Append(L10n.T("pb.nodata_hdr"));
			stringBuilder5.Append(L10n.T("pb.nodata_line"));
		}
		if (!flag && !string.IsNullOrEmpty(o.GameDate))
		{
			stringBuilder5.Append(L10n.F("pb.date_hdr", o.GameDate));
		}
		// [도구 호출] (0.53.8) — 1차 자동 조회(위쪽의 게임 자료·외부 검색 블록)는 이미 붙어 있으므로,
		// «그 근거로 부족할 때만» 도구를 부르라는 조건문으로 넣는다. 서버가 tools를 거부하면 SendWithTools가
		// 도구 없이 재시도하지만 프롬프트 절은 요청 시점에는 알 수 없으므로 설정 기준으로 함께 나간다.
		if (o.Tools)
		{
			stringBuilder5.Append(L10n.T("pb.tools_hdr"));
		}
		int pSay0 = stringBuilder5.Length; // 0.58.16 — 여기까지: 조회·세계관·날짜·도구 절
		stringBuilder5.Append(L10n.T("pb.say_hdr"));
		stringBuilder5.Append(L10n.F("pb.say_id", value));
		if (o.StageDirections)
		{
			stringBuilder5.Append(L10n.F("pb.say_len_stage", Math.Max(1, o.Paragraphs)));
		}
		else
		{
			stringBuilder5.Append(L10n.F("pb.say_len_plain", Math.Max(1, o.Paragraphs)));
		}
		stringBuilder5.Append(L10n.T("pb.say_basis"));
		stringBuilder5.Append(L10n.T("pb.say_fact"));
		stringBuilder5.Append(L10n.T("pb.say_outside"));
		stringBuilder5.Append(L10n.T("pb.say_escape"));
		stringBuilder5.Append(L10n.T("pb.say_future"));
		stringBuilder5.Append(L10n.T("pb.say_nomd"));
		if (num4 > 0)
		{
			stringBuilder5.Append(L10n.T("pb.say_titles"));
		}
		stringBuilder5.Append(L10n.T("pb.say_ongoing"));
		stringBuilder5.Append(L10n.T("pb.say_norepeat"));
		stringBuilder5.Append(L10n.T("pb.say_second"));
		stringBuilder5.Append(DataRule(o.DataScope));
		stringBuilder5.Append(SpoilerRule(o.SpoilerLevel));
		stringBuilder5.Append(ExplainRule(o.Explain));
		stringBuilder5.Append((!o.Secretary) ? RoleplayRule() : SecretaryRule());
		int pRules = stringBuilder5.Length; // 0.58.16 — 여기까지: 답변 규칙 절
		// ── 맨 아랫단: 표정 결정 지시 → 말투 예시(표정 사전 또는 혼합) ──
		// 모든 정황 자료(인물지·경험 기록·조회 결과·현재 상황·예전 대화 검색)를 위에 먼저 펼쳐 두고
		// «상황을 먼저 파악한 다음 표정을 정해 말하기» 순서로 읽히게 한다 — 한 대사만 보고 톤이 흔들리는 것 방지.
		if (o.MoodCodes != null && o.MoodCodes.Count > 1)
		{
			string def = "normal";
			for (int g = 0; g < o.MoodCodes.Count; g++)
			{
				if (string.Equals(o.MoodCodes[g], "normal", StringComparison.OrdinalIgnoreCase))
				{
					def = o.MoodCodes[g];
					break;
				}
			}
			if (o.GroupMoodTone && anyMoodTags)
			{
				// «표정 사전» 단일 세션 — 선택 호출 없이, 예시 블록을 표정 사전(事典) 삼아 그 자리에서 고르게 한다.
				stringBuilder5.Append(L10n.T("pb.mooddict_hdr"));
				stringBuilder5.Append(L10n.T("pb.mooddict_1"));
				stringBuilder5.Append(L10n.T("pb.mooddict_2"));
				stringBuilder5.Append(L10n.F("pb.mooddict_3", def));
				stringBuilder5.Append(L10n.F("pb.mooddict_4", string.Join(", ", o.MoodCodes.ToArray())));
			}
			else
			{
				// «표정 사전»이 꺼져 있거나 표정 기록이 없는 팩 — 답변 끝에서 고르는 기존 방식.
				stringBuilder5.Append(L10n.T("pb.moodtag_hdr"));
				stringBuilder5.Append(L10n.F("pb.moodtag_1", def));
				stringBuilder5.Append(L10n.F("pb.mooddict_4", string.Join(", ", o.MoodCodes.ToArray())));
			}
		}
		if (stringBuilder4.Length > 0)
		{
			if (o.GroupMoodTone)
			{
				// 0.54.9 — 표정 사전 모드는 블록마다 자체 라벨([감정 예시]·[비율별 추가])이 있으니 옛 통틀어머리를 겹치지 않게 하고, 주의만 접두로 둔다.
				stringBuilder5.Append(L10n.F("pb.emotion_extra_n", playerName));
			}
			else
			{
				stringBuilder5.Append(L10n.F("pb.tone_note1", playerName));
				if (anyMoodTags)
				{
					stringBuilder5.Append(L10n.T("pb.tone_suffix_flat"));
				}
				stringBuilder5.Append(")\n");
			}
			stringBuilder5.Append(stringBuilder4);
		}
		// [말투] 규칙(0.53.8) — 방금 내려간 예시에서 자칭·호칭·문장 끝을 뽑아 규칙으로 못 박는다(StyleGuard 이식).
		string styleBlock = StyleRules.Build(toneLines, playerName2);
		if (styleBlock.Length > 0)
		{
			stringBuilder5.Append(styleBlock);
		}
		int pTail = stringBuilder5.Length; // 0.58.16 — 여기까지: 표정 사전·예시·말투 규칙
		// ── 프롬프트 최하단(0.58.12) — [지금 감정] → [최근 이야기] → [최근 대화] → [화자와의 최근 대화] → «이어서 연기» 순.
		// [지금 감정]은 회상에서 확인한 «그 인물 마지막 발언»의 표정과 같은 표정 대사 최대 12개. 감정을 다시 판단시키지 않고 그 어투를 잇게 한다.
		if (!flag && !string.IsNullOrEmpty(o.LastMood))
		{
			List<string> nowLines = new List<string>();
			int moodCap = (o.LastMoodLines != null) ? o.LastMoodLines.Count : 12; // 품질별 개수(BuildSystem) — 예전 하드코딩 12로 되돌아가던 문제
			if (o.LastMoodLines != null) // 0.58.15 — 전체 풀에서 같은 표정으로 뽑아 준 줄을 먼저 담고, 모자라면 말투 샘플 행으로 채운다
			{
				for (int ml = 0; ml < o.LastMoodLines.Count && nowLines.Count < moodCap; ml++)
				{
					if (!string.IsNullOrEmpty(o.LastMoodLines[ml]))
					{
						nowLines.Add(o.LastMoodLines[ml]);
					}
				}
			}
			for (int mn = 0; lines != null && mn < lines.Count && nowLines.Count < moodCap; mn++)
			{
				if (!string.Equals(MoodCode(lines[mn]), o.LastMood, StringComparison.Ordinal))
				{
					continue;
				}
				string tx = ((lines[mn].Length <= 1) ? string.Empty : lines[mn][1]);
				if (Lang.Cur != Lang.Ko && lines[mn].Length > 0)
				{
					tx = TextSource.Get("Story/" + lines[mn][0]) ?? string.Empty; // 비한국어는 그 언어로 해석(혼언 방지)
				}
				tx = Flat(tx);
				if (tx.Length > 400)
				{
					tx = tx.Substring(0, 400) + "…";
				}
				if (tx.Length > 0)
				{
					nowLines.Add(tx);
				}
			}
			if (nowLines.Count > 0)
			{
				stringBuilder5.Append(L10n.F("pb.mood_now_hdr", o.LastMood, nowLines.Count));
				for (int nw = 0; nw < nowLines.Count; nw++)
				{
					stringBuilder5.Append("- ").Append(nowLines[nw]).Append('\n');
				}
			}
		}
		if (!flag && o.RecentStory != null && o.RecentStory.Count > 0)
		{
			stringBuilder5.Append(L10n.T("pb.recent_story_hdr"));
			for (int st = 0; st < o.RecentStory.Count; st++)
			{
				if (!string.IsNullOrEmpty(o.RecentStory[st]))
				{
					stringBuilder5.Append("- ").Append(o.RecentStory[st]).Append('\n');
				}
			}
		}
		if (!flag && o.RecentChat != null && o.RecentChat.Count > 0)
		{
			stringBuilder5.Append(L10n.T("pb.recent_hdr"));
			for (int rt = 0; rt < o.RecentChat.Count; rt++)
			{
				if (!string.IsNullOrEmpty(o.RecentChat[rt]))
				{
					stringBuilder5.Append("- ").Append(o.RecentChat[rt]).Append('\n');
				}
			}
		}
		if (!flag && o.RecentWithMe != null && o.RecentWithMe.Count > 0)
		{
			stringBuilder5.Append(L10n.T("pb.recent_with_hdr"));
			for (int rw = 0; rw < o.RecentWithMe.Count; rw++)
			{
				if (!string.IsNullOrEmpty(o.RecentWithMe[rw]))
				{
					stringBuilder5.Append("- ").Append(o.RecentWithMe[rw]).Append('\n');
				}
			}
		}
		// «이어서 연기»(0.58.9, 감정 계승 강화 0.58.12) — 프롬프트 마지막 자리.
		if (!flag && ((o.RecentChat != null && o.RecentChat.Count > 0) || (o.RecentWithMe != null && o.RecentWithMe.Count > 0) || (o.RecentStory != null && o.RecentStory.Count > 0)))
		{
			stringBuilder5.Append(L10n.T("pb.recent_anchor"));
		}
		// [답변 형식](0.58.13) — 최하단에 자료·감정 블록을 쌓자 모델이 «분석 과정을 먼저 출력»하는 부작용(사용자 2회 재현).
		// 지시 마지막 자리에 «대사만» 가드를 두어 추론문·괄호 지문을 막는다.
		if (!string.IsNullOrEmpty(o.NovelBlock)) // 0.59.1 — [소설 형식] 규칙 + [배경 — 이 이야기의 무대](사용자 지정)
		{
			stringBuilder5.Append(o.NovelBlock);
		}
		// 0.59.6 — «알려진 별칭»: 별칭과 등재 이름은 동일인(대본 스캔 검증) — 새 인물로 쪼개지 않게 한다.
		{
			stringBuilder5.Append(L10n.T("pb.alias_hdr"));
			stringBuilder5.Append(L10n.T("pb.alias_body"));
		}
		// 0.59.0 — 장기 기억: [필수 HOOK] 3조는 항상, [사용자 지침]·[장기 기억]은 내용 있을 때만(최하단 = 주의 집중).
		if (o.MemoryOn)
		{
			stringBuilder5.Append(L10n.T("pb.hook_hdr"));
			stringBuilder5.Append(L10n.T("pb.hook1"));
			stringBuilder5.Append(L10n.T("pb.hook2"));
			stringBuilder5.Append(L10n.T("pb.hook3"));
			if (!string.IsNullOrEmpty(o.MemoryGuidelines))
			{
				stringBuilder5.Append(L10n.T("pb.mem_hdr"));
				stringBuilder5.Append(o.MemoryGuidelines.Trim()).Append('\n');
			}
			if (!string.IsNullOrEmpty(o.MemoryFacts))
			{
				stringBuilder5.Append(L10n.T("pb.fact_hdr"));
				stringBuilder5.Append(o.MemoryFacts.Trim()).Append('\n');
			}
		}
		stringBuilder5.Append(L10n.T("pb.output_guard"));
		string promptOut = stringBuilder5.ToString(); // 0.58.16 — 어느 블록이 몇 자 먹었는지 매 조립 후 실측(사용자 요구)
		int totalP = promptOut.Length;
		LastBreakdown = "[프롬프트 조각] 총 " + totalP + "자"
			+ " · 인물·인물지 " + (szCard + szIntro2)
			+ " · 성격·메모 " + (pNotes - szCard - szIntro2)
			+ " · 경험·관계 " + (pLogs - pNotes)
			+ " · 조회·세계관 " + (pSay0 - pLogs) + "(자동조회 본문 " + ((o.InternalHits != null) ? o.InternalHits.Length : 0) + ")"
			+ " · 규칙 " + (pRules - pSay0)
			+ " · 표정사전·예시 " + (pTail - pRules)
			+ " · 최하단(감정·최근·가드) " + (totalP - pTail);
		return promptOut;
	}

	// 인물지 문단 실시간 읽기(0.54.3) — 키를 게임과 동일하게(CharacterIntroN/<id>): 비한국어는 TextSource(언어 테이블), 없으면 게임 런타임 테이블로 읽는다. 둘 다 실패 시 null.
	private static string IntroFromGame(string id, int index)
	{
		string key = "CharacterIntro" + index + "/" + id;
		string text = TextSource.Get(key);
		if (string.IsNullOrEmpty(text))
		{
			text = GameProgress.TableText(key);
		}
		return text;
	}

	private static bool IsMostlyIntro(string body, StringBuilder intro)
	{
		if (intro == null || intro.Length < 40)
		{
			return false;
		}
		string value = ((body.Length <= 60) ? body : body.Substring(0, 60));
		return intro.ToString().IndexOf(value, StringComparison.Ordinal) >= 0;
	}

	private static string Flat(string s)
	{
		if (string.IsNullOrEmpty(s))
		{
			return string.Empty;
		}
		return s.Replace("\r", " ").Replace("\n", " ").Replace("\t", " ")
			.Trim();
	}

	internal static string Eul(string w)
	{
		if (Lang.Cur != Lang.Ko)
		{
			return string.Empty; // 조사 없음(비한국어 템플릿에서는 자리표시자만 통과)
		}
		if (string.IsNullOrEmpty(w))
		{
			return "을";
		}
		char c = w[w.Length - 1];
		if (c < '가' || c > '힣')
		{
			return "을";
		}
		return ((c - 44032) % 28 != 0) ? "을" : "를";
	}

	// 주격 조사(이/가). Eul과 같은 방식.
	internal static string Ga(string w)
	{
		if (Lang.Cur != Lang.Ko)
		{
			return string.Empty;
		}
		if (string.IsNullOrEmpty(w))
		{
			return "이";
		}
		char c = w[w.Length - 1];
		if (c < '가' || c > '힣')
		{
			return "이";
		}
		return ((c - 44032) % 28 != 0) ? "이" : "가";
	}

	// 플레이어 호칭 기본값 — 설정에 손대지 않은 «조활»이면 언어별 기본 이름(赵活/趙活…)을 쓴다(비한국어 프롬프트에 한글 섞임 방지).
	internal static string ResolvePlayerName(string configured)
	{
		if (Lang.Cur == Lang.Ko)
		{
			return Nz(configured, L10n.T("pb.playerdef"));
		}
		if (string.IsNullOrEmpty(configured) || configured == "조활")
		{
			return L10n.T("pb.playerdef");
		}
		return configured;
	}

	// 인물-플레이어 관계 호칭의 기본값 처리는 ResolvePlayerName과 같은 원칙. 단 한국어에서 이름을 비운 경우는 기존처럼 괄호 전체를 생략한다(null 반환).
	internal static string ResolveUserName(string configured)
	{
		if (Lang.Cur == Lang.Ko)
		{
			return configured;
		}
		if (string.IsNullOrEmpty(configured) || configured == "당문 제자")
		{
			return L10n.T("pb.userdef");
		}
		return configured;
	}

	private static string Nz(string s, string fallback)
	{
		return (!string.IsNullOrEmpty(s)) ? s : fallback;
	}

	internal static int EstimateTokens(string text)
	{
		if (string.IsNullOrEmpty(text))
		{
			return 0;
		}
		int num = 0;
		int num2 = 0;
		for (int i = 0; i < text.Length; i++)
		{
			if (text[i] < '\u0080')
			{
				num++;
			}
			else
			{
				num2++;
			}
		}
		return (int)Math.Ceiling((double)num / 4.0 + (double)num2 * 0.8);
	}
}
