using System;
using System.Collections.Generic;
using System.Text;

namespace LOMChat;

// 대사 블록 기억 — 키워드 검색이 찾은 대사 키의 블록(키에서 마지막 줄 번호를 뺀 접두사)을 확인해
//   «자기가 말한 대사»(내 기억)와 «블록에 자신이 등장한 대사»(들은 기억)를 구분해 장기 기억에 남긴다.
//   화자 판정은 PackLoader.SpeakerIdOf(dialogue_by_character 색인)로 한다.
internal static class BlockMemory
{
	// hits: SearchDialogueRanked 결과 { 키워드, key, 본문, 순위 }. selfId가 블록에 없으면 버린다.
	internal static void RecordHits(PackLoader pack, List<string[]> hits, string selfId)
	{
		if (pack == null || hits == null || string.IsNullOrEmpty(selfId))
		{
			return;
		}
		HashSet<string> done = new HashSet<string>(StringComparer.Ordinal);
		for (int i = 0; i < hits.Count; i++)
		{
			string key = hits[i].Length > 1 ? hits[i][1] : null;
			if (string.IsNullOrEmpty(key))
			{
				continue;
			}
			int u = key.LastIndexOf('_');
			if (u <= 0)
			{
				continue;
			}
			string prefix = key.Substring(0, u);
			if (!done.Add(prefix))
			{
				continue;
			}
			List<string[]> block = pack.BlockRows(prefix);
			if (block.Count == 0)
			{
				continue;
			}
			bool selfSaid = false;
			bool selfPresent = false;
			for (int j = 0; j < block.Count; j++)
			{
				string sid = pack.SpeakerIdOf(block[j][0]);
				if (string.Equals(sid, selfId, StringComparison.Ordinal))
				{
					selfPresent = true;
					if (block[j][0] == key)
					{
						selfSaid = true;
					}
				}
			}
			if (!selfPresent)
			{
				continue; // 자신이 없는 블록은 이 인물의 기억이 아니다
			}
			string kind = selfSaid ? "말함" : "들음";
			string hitText = hits[i].Length > 2 ? (hits[i][2] ?? string.Empty) : string.Empty;
			MemoryStore.SaveBlockMemory(selfId, prefix, kind, hitText);
		}
	}
}
