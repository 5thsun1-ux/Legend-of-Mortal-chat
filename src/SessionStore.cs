using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace LOMChat;

// 대화 저장소 — «대화 한 번 = 파일 하나» (0.48.0부터).
// 예전에는 인물당 파일 하나로 새 대화가 시작되면 그 파일이 교체돼 마지막 대화만 남았다.
// 이제 [새 대화]를 누르면 다음 저장부터 <인물>__yyyyMMdd_HHmmss.json 새 파일에 이어 붙이고,
// 지난 대화 파일은 [이 대화 삭제]로 직접 지우지 않는 한 절대 사라지지 않는다(커피모드의 지난 대화 목록처럼).
// 파일 안의 "id" 필드는 논리 키(인물 id / 단체+a,b) 그대로 — ArchiveSearch의 범위 판정이 계속 그걸 쓴다.
// 예전 형식 단일 파일 <인물>.json도 삭제하지 않고 목록·불러오기 대상에 그대로 포함한다.
internal sealed class SessionStore
{
	internal string Dir = string.Empty;

	// key → 지금 열려 있는 대화의 스탬프("" = 예전 형식 단일 파일). Save는 이 인스턴스에 이어 쓰고, StartNew가 비우면 새 파일이 열린다.
	private readonly Dictionary<string, string> _current = new Dictionary<string, string>(StringComparer.Ordinal);

	internal sealed class ConversationInfo
	{
		internal string Stamp = string.Empty; // "" → 예전 형식 단일 파일
		internal DateTime Mtime;
		internal int Count;                    // system 제외 메시지 수
		internal string FirstUser = string.Empty;
	}

	internal SessionStore(string dir)
	{
		Dir = dir;
		try
		{
			Directory.CreateDirectory(Dir);
		}
		catch
		{
		}
	}

	private string LegacyPathFor(string id)
	{
		return Path.Combine(Dir, PackLoader.SafeName(id) + ".json");
	}

	private string PathForStamp(string id, string stamp)
	{
		return Path.Combine(Dir, PackLoader.SafeName(id) + "__" + stamp + ".json");
	}

	// 이 키의 모든 대화 인스턴스(예전 형식 단일 파일 포함) — 최신순. 목록 UI가 쓴다.
	internal List<ConversationInfo> ListConversations(string id)
	{
		List<ConversationInfo> list = new List<ConversationInfo>();
		string safe = PackLoader.SafeName(id);
		try
		{
			if (Directory.Exists(Dir))
			{
				foreach (string f in Directory.GetFiles(Dir, safe + "__*.json"))
				{
					ConversationInfo ci = new ConversationInfo();
					string name = Path.GetFileNameWithoutExtension(f);
					int sep = name.LastIndexOf("__", StringComparison.Ordinal);
					ci.Stamp = ((sep >= 0) ? name.Substring(sep + 2) : string.Empty);
					Fill(ci, f);
					list.Add(ci);
				}
				if (File.Exists(LegacyPathFor(id)))
				{
					ConversationInfo ci2 = new ConversationInfo();
					ci2.Stamp = string.Empty;
					Fill(ci2, LegacyPathFor(id));
					list.Add(ci2);
				}
			}
		}
		catch
		{
		}
		list.Sort(delegate(ConversationInfo a, ConversationInfo b) { return b.Mtime.CompareTo(a.Mtime); });
		return list;
	}

	private static void Fill(ConversationInfo ci, string file)
	{
		try
		{
			ci.Mtime = File.GetLastWriteTime(file);
		}
		catch
		{
		}
		try
		{
			object root = Json.Parse(File.ReadAllText(file, Encoding.UTF8));
			if (Json.Get(root, "messages") is List<object> arr)
			{
				for (int i = 0; i < arr.Count; i++)
				{
					string role = Json.GetStr(arr[i], "role");
					string text = Json.GetStr(arr[i], "content");
					if (string.IsNullOrEmpty(text) || role == "system")
					{
						continue;
					}
					ci.Count++;
					if (ci.FirstUser.Length == 0 && role == "user")
					{
						string t = text.Replace('\n', ' ').Replace('\r', ' ');
						ci.FirstUser = ((t.Length > 34) ? (t.Substring(0, 34) + "…") : t);
					}
				}
			}
		}
		catch
		{
		}
	}

	// 가장 최근 대화를 연다 — 인물/방 전환 때 쓰는 경로.
	internal List<ChatMsg> Load(string id)
	{
		List<ConversationInfo> all = ListConversations(id);
		if (all.Count == 0)
		{
			return new List<ChatMsg>();
		}
		return LoadStamp(id, all[0].Stamp);
	}

	internal List<ChatMsg> LoadStamp(string id, string stamp)
	{
		List<ChatMsg> list = new List<ChatMsg>();
		string path = ((stamp ?? string.Empty).Length == 0) ? LegacyPathFor(id) : PathForStamp(id, stamp);
		if (!File.Exists(path))
		{
			return list;
		}
		try
		{
			object root = Json.Parse(File.ReadAllText(path, Encoding.UTF8));
			if (!(Json.Get(root, "messages") is List<object> list2))
			{
				return list;
			}
			for (int i = 0; i < list2.Count; i++)
			{
				string str = Json.GetStr(list2[i], "role");
				string str2 = Json.GetStr(list2[i], "content");
				if (!string.IsNullOrEmpty(str) && !string.IsNullOrEmpty(str2))
				{
					if (LlmClient.IsInterruptMarker(str2)) // 0.58.15 — 서버가 저장해 놓은 «중단 마커» 발화는 대화로 로드하지 않는다(화면·전송 모두에서 제거)
					{
						continue;
					}
					if (str2.Contains("viewBox") || str2.Contains("w3.org/2000/svg")) // 0.58.18 — 한때 답변에 날조된 «아바타 코드»가 히스토리에 박혀 재학습된다 — 화면·전송에서 제거
					{
						continue;
					}
					list.Add(new ChatMsg(str, str2));
				}
			}
			_current[id] = stamp ?? string.Empty; // 이 인스턴스를 지금 대화로 채택
		}
		catch
		{
		}
		return list;
	}

	// 다음 Save부터 새 파일에 쓴다 — 지난 대화 파일은 건드리지 않는다.
	internal void StartNew(string id)
	{
		lock (_current)
		{
			_current.Remove(id);
		}
	}

	internal string CurrentStamp(string id)
	{
		lock (_current)
		{
			string s;
			return _current.TryGetValue(id, out s) ? s : null;
		}
	}

	internal bool HasAny(string id)
	{
		return ListConversations(id).Count > 0;
	}

	// 이 키 대화 파일들의 가장 최근 수정 시각(단체방 목록 정렬용). 없으면 MinValue.
	internal DateTime LatestWrite(string id)
	{
		List<ConversationInfo> all = ListConversations(id);
		return (all.Count > 0) ? all[0].Mtime : DateTime.MinValue;
	}

	internal void Save(string id, List<ChatMsg> messages)
	{
		bool any = false;
		if (messages != null)
		{
			for (int i = 0; i < messages.Count; i++)
			{
				ChatMsg m = messages[i];
				if (m != null && !string.IsNullOrEmpty(m.Content) && !(m.Role == "system"))
				{
					any = true;
					break;
				}
			}
		}
		string stamp;
		lock (_current)
		{
			if (!_current.TryGetValue(id, out stamp))
			{
				if (!any)
				{
					return; // 빈 대화로 빈 파일은 만들지 않는다 — [새 대화]를 눌러도 아무 파일도 생기지 않음
				}
				stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss_fff"); // 밀리초까지 — 초 안에 새 대화가 반복돼도 파일이 안 겹침
				_current[id] = stamp;
			}
		}
		if (!any)
		{
			return; // 열린 인스턴스를 비운 저장(이례적) — 기존 파일은 보존하고 건너뛴다
		}
		StringBuilder stringBuilder = new StringBuilder();
		stringBuilder.Append("{\n  \"id\": ").Append(Json.Str(id)).Append(",\n");
		stringBuilder.Append("  \"updated\": ").Append(Json.Str(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"))).Append(",\n");
		stringBuilder.Append("  \"messages\": [\n");
		int num = 0;
		for (int i2 = 0; i2 < messages.Count; i2++)
		{
			ChatMsg chatMsg = messages[i2];
			if (chatMsg != null && !string.IsNullOrEmpty(chatMsg.Content) && !(chatMsg.Role == "system"))
			{
				if (num > 0)
				{
					stringBuilder.Append(",\n");
				}
				stringBuilder.Append("    {\"role\": ").Append(Json.Str(chatMsg.Role)).Append(", \"content\": ")
					.Append(Json.Str(chatMsg.Content))
					.Append('}');
				num++;
			}
		}
		stringBuilder.Append("\n  ]\n}\n");
		try
		{
			string dest = ((stamp ?? string.Empty).Length == 0) ? LegacyPathFor(id) : PathForStamp(id, stamp);
			File.WriteAllText(dest, stringBuilder.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
		}
		catch
		{
		}
	}

	// 지금 열려 있는 대화 파일만 삭제 — 다른 지난 대화는 그대로 남는다.
	internal bool DeleteCurrent(string id)
	{
		string stamp;
		lock (_current)
		{
			if (!_current.TryGetValue(id, out stamp))
			{
				return false;
			}
			_current.Remove(id);
		}
		return DeleteStamp(id, stamp);
	}

	internal bool DeleteStamp(string id, string stamp)
	{
		stamp = stamp ?? string.Empty;
		bool deleted = false;
		try
		{
			string path = (stamp.Length == 0) ? LegacyPathFor(id) : PathForStamp(id, stamp);
			if (File.Exists(path))
			{
				File.Delete(path);
				deleted = true;
			}
		}
		catch
		{
		}
		lock (_current)
		{
			string s;
			if (_current.TryGetValue(id, out s) && s == stamp)
			{
				_current.Remove(id);
			}
		}
		return deleted;
	}

	// 지금 열려 있는 대화의 파일명 — 예전 대화 검색(RAG) 범위를 «이 대화 하나»로 좁히는 기준. 인스턴스가 없으면 null.
	internal string CurrentFileName(string id)
	{
		lock (_current)
		{
			string s;
			if (!_current.TryGetValue(id, out s))
			{
				return null;
			}
			return PackLoader.SafeName(id) + (((s ?? string.Empty).Length == 0) ? string.Empty : ("__" + s)) + ".json";
		}
	}

	internal bool IsCurrent(string id, string stamp)
	{
		lock (_current)
		{
			string s;
			return _current.TryGetValue(id, out s) && s == (stamp ?? string.Empty);
		}
	}
}
