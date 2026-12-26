using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace LOMChat;

// «예전 대화 기록» 검색(RAG) — 범위는 **지금 열려 있는 대화 파일 하나**로 한정한다(2026-11-19 요구).
// 세션 폴더에는 회차·상황이 다른 대화들이 여러 개 쌓이지만, 그중 다른 대화까지 함께 검색하면
// 각기 다른 자리에서 한 말이 뒤섞여 인물 말이 엉키므로 «이 대화 안에서 최근 창에 밀려 안 보이는 앞부분»만 찾는다.
// 파일은 읽기 전용 — 압축·요약으로 원문을 지우는 방식이 아니라, 원문을 두고 필요한 줄만 다시 꺼낸다.
internal static class ArchiveSearch
{
	private sealed class Doc
	{
		internal string File = string.Empty; // 소속 파일명(= 대화 한 개). 범위 판정의 기준.
		internal string Date = string.Empty; // 파일의 updated (yyyy-MM-dd HH:mm:ss)
		internal int Order; // 파일 안에서의 순서 (시간 순 정렬용)
		internal string Role = string.Empty; // user / assistant
		internal string Text = string.Empty;
		internal int Score;
	}

	private static readonly List<Doc> _docs = new List<Doc>();

	private static string _stamp = string.Empty; // 디렉터리 스냅샷 — 바뀌었을 때만 다시 읽는다

	// 매 요청마다 파일 목록·크기만 비교해(수십 개, 수 ms) 바뀐 세션만 다시 색인한다. 파일은 읽기 전용.
	private static void EnsureFresh(string dir)
	{
		StringBuilder sb = new StringBuilder();
		try
		{
			if (!Directory.Exists(dir))
			{
				return;
			}
			foreach (string file in Directory.GetFiles(dir, "*.json"))
			{
				FileInfo fi = new FileInfo(file);
				sb.Append(fi.Name).Append('|').Append(fi.LastWriteTimeUtc.Ticks).Append('|').Append(fi.Length).Append(';');
			}
		}
		catch
		{
			return; // 읽기 실패 — 기존 색인 유지
		}
		string stamp = sb.ToString();
		if (stamp == _stamp)
		{
			return;
		}
		List<Doc> docs = new List<Doc>();
		foreach (string file2 in Directory.GetFiles(dir, "*.json"))
		{
			try
			{
				string raw = File.ReadAllText(file2, Encoding.UTF8);
				object root = Json.Parse(raw);
				if (root == null)
				{
					continue;
				}
				string updated = Json.GetStr(root, "updated") ?? string.Empty;
				if (!(Json.Get(root, "messages") is List<object> arr))
				{
					continue;
				}
				string fileName = Path.GetFileName(file2);
				for (int i = 0; i < arr.Count; i++)
				{
					string role = Json.GetStr(arr[i], "role");
					string text = Json.GetStr(arr[i], "content");
					if (string.IsNullOrEmpty(text) || role == "system")
					{
						continue;
					}
					docs.Add(new Doc { File = fileName, Date = updated, Order = i, Role = role ?? string.Empty, Text = text });
				}
			}
			catch
			{
				// 지금 저장 중인 파일이면 스킵 — 다음 요청에서 다시 읽힘
			}
		}
		lock (_docs)
		{
			_docs.Clear();
			_docs.AddRange(docs);
		}
		_stamp = stamp;
	}

	// 검색: 키워드(리타이어나와 같은 규칙)가 «지금 대화(currentFile)」 기록에 몇 번 뜨는 셈해 관련 줄만 돌려준다.
	//   currentFile — 지금 열려 있는 대화의 파일명(SessionStore.CurrentFileName). 없으면(아직 저장 전) 검색할 게 없다.
	//   liveDupes  — 이번 요청에 이미 그대로 실려 가는 최근 창 안의 문장들 — 같은 줄 중복 injection 방지.
	internal static List<string> Search(string dir, string query, string currentFile, HashSet<string> liveDupes, int max)
	{
		List<string> result = new List<string>();
		if (string.IsNullOrEmpty(currentFile))
		{
			return result; // 이 대화는 아직 저장된 파일이 없다 — 새로 연 대화에서 검색할 «먼저 한 말»은 없음
		}
		try
		{
			EnsureFresh(dir);
			List<string> keys = Retriever.Keywords(query, 6);
			if (keys.Count == 0)
			{
				return result;
			}
			List<Doc> hits = new List<Doc>();
			lock (_docs)
			{
				for (int i = 0; i < _docs.Count; i++)
				{
					Doc d = _docs[i];
					if (!string.Equals(d.File, currentFile, StringComparison.OrdinalIgnoreCase))
					{
						continue; // 다른 대화(다른 회차·다른 상황) — 절대 섞지 않는다
					}
					if (liveDupes != null && liveDupes.Contains(d.Text))
					{
						continue; // 이미 최근 대화로 같이 보내지는 줄
					}
					int score = 0;
					string text = d.Text.ToLowerInvariant();
					for (int k = 0; k < keys.Count; k++)
					{
						string key = keys[k].ToLowerInvariant();
						int idx = 0;
						while ((idx = text.IndexOf(key, idx, StringComparison.Ordinal)) >= 0)
						{
							score += (key.Length >= 3) ? 2 : 1;
							idx += key.Length;
						}
					}
					if (score == 0)
					{
						continue;
					}
					d.Score = score;
					hits.Add(d);
				}
			}
			if (hits.Count == 0)
			{
				return result;
			}
			hits.Sort(delegate(Doc a, Doc b)
			{
				int c = b.Score.CompareTo(a.Score);
				if (c != 0)
				{
					return c;
				}
				c = string.CompareOrdinal(a.Date ?? string.Empty, b.Date ?? string.Empty);
				return (c != 0) ? c : a.Order.CompareTo(b.Order);
			});
			// 상위 max개를 골라 — 읽기는 편하게 시간 순으로 다시 놓고 인용한다.
			List<Doc> top = new List<Doc>();
			for (int i = 0; i < hits.Count && top.Count < max; i++)
			{
				if (hits[i].Score >= 2)
				{
					top.Add(hits[i]);
				}
			}
			top.Sort(delegate(Doc a, Doc b)
			{
				int c = string.CompareOrdinal(a.Date ?? string.Empty, b.Date ?? string.Empty);
				return (c != 0) ? c : a.Order.CompareTo(b.Order);
			});
			for (int t = 0; t < top.Count; t++)
			{
				Doc d2 = top[t];
				string body = d2.Text.Replace('\n', ' ').Replace('\r', ' ');
				if (body.Length > 140)
				{
					body = body.Substring(0, 140) + "…";
				}
				string who = (d2.Role == "user") ? "당신" : "답변";
				string date = ShortDate(d2.Date);
				StringBuilder line = new StringBuilder("- (");
				if (date.Length > 0)
				{
					line.Append(date).Append(" · ");
				}
				line.Append("이 대화 앞에서) ").Append(who).Append(": ").Append(body);
				result.Add(line.ToString());
			}
		}
		catch
		{
		}
		return result;
	}

	// 날짜 라벨 보정용 — Search가 Doc.Date를 붙이기 쉽게 잘라 둔다(yyyy-MM-dd → MM.dd).
	internal static string ShortDate(string updated)
	{
		if (string.IsNullOrEmpty(updated) || updated.Length < 10)
		{
			return string.Empty;
		}
		return updated.Substring(5, 5).Replace('-', '.');
	}
}
