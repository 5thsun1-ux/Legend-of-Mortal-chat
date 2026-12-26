using System;
using System.Collections.Generic;
using System.Text;

using Object = UnityEngine.Object;
namespace LOMExtract;

internal sealed class PersonaSource
{
	internal readonly List<PersonaRecord> Records = new List<PersonaRecord>();

	internal readonly List<string> Diag = new List<string>();

	internal int Build(Dictionary<string, string> texts, object resolver, EnumSource enums, PortraitSource portraits)
	{
		Records.Clear();
		List<string> list = new List<string>();
		HashSet<string> hashSet = new HashSet<string>(StringComparer.Ordinal);
		List<string> list2 = ((enums == null) ? new List<string>() : enums.Ids());
		for (int i = 0; i < list2.Count; i++)
		{
			if (hashSet.Add(list2[i]))
			{
				list.Add(list2[i]);
			}
		}
		int num = 0;
		if (texts != null)
		{
			foreach (KeyValuePair<string, string> text4 in texts)
			{
				if (text4.Key.Length > "Character/".Length && string.CompareOrdinal(text4.Key, 0, "Character/", 0, "Character/".Length) == 0)
				{
					string text = text4.Key.Substring("Character/".Length);
					if (text.Length != 0 && hashSet.Add(text))
					{
						list.Add(text);
						num++;
					}
				}
			}
		}
		int num2 = 0;
		if (portraits != null)
		{
			List<string> list3 = portraits.Ids();
			for (int j = 0; j < list3.Count; j++)
			{
				if (hashSet.Add(list3[j]))
				{
					list.Add(list3[j]);
					num2++;
				}
			}
		}
		Diag.Add("enum id " + list2.Count + ", Lean Character/ 신규 " + num + ", 초상화 신규 " + num2 + ", 합계 " + list.Count);
		int num3 = 0;
		int num4 = 0;
		for (int k = 0; k < list.Count; k++)
		{
			string text2 = list[k];
			PersonaRecord personaRecord = new PersonaRecord();
			personaRecord.Id = text2;
			if (enums != null)
			{
				personaRecord.Enum = enums.EnumOf(text2);
				personaRecord.Member = enums.MemberOf(text2);
			}
			personaRecord.Name = Lookup(texts, resolver, "Character/" + text2);
			string rawTitle = Lookup(texts, resolver, "CharacterTitle/" + text2);
			personaRecord.Title = LOMChat.PackLoader.IsProdKeyword(rawTitle) ? string.Empty : rawTitle; // 제작용 키워드(m_StringValue 등) 제외
			for (int l = 0; l < 5; l++)
			{
				string text3 = Lookup(texts, resolver, "CharacterIntro" + l + "/" + text2);
				if (!string.IsNullOrEmpty(text3) && !LOMChat.PackLoader.IsProdKeyword(text3))
				{
					personaRecord.Intro.Add(text3);
				}
			}
			if (portraits != null)
			{
				List<PortraitRow> list4 = portraits.For(text2);
				for (int m = 0; m < list4.Count; m++)
				{
					personaRecord.Portraits.Add(list4[m]);
				}
			}
			if (personaRecord.Name.Length > 0)
			{
				num4++;
			}
			if (personaRecord.Intro.Count > 0)
			{
				num3++;
			}
			Records.Add(personaRecord);
		}
		Diag.Add("이름 확보 " + num4 + "/" + list.Count + ", 인물지 확보 " + num3 + "/" + list.Count);
		return Records.Count;
	}

	private static string Lookup(Dictionary<string, string> texts, object resolver, string key)
	{
		if (texts != null && texts.TryGetValue(key, out var value) && !string.IsNullOrEmpty(value))
		{
			return value;
		}
		if (resolver != null)
		{
			string text = GameBridge.CallString(resolver, "GetString", key);
			if (!string.IsNullOrEmpty(text) && text != key)
			{
				return text;
			}
		}
		return string.Empty;
	}

	internal string ToJson(PersonaRecord r)
	{
		StringBuilder stringBuilder = new StringBuilder();
		stringBuilder.Append("{\n");
		stringBuilder.Append("  \"id\": ").Append(Pack.Q(r.Id)).Append(",\n");
		stringBuilder.Append("  \"enum\": ").Append(Pack.Q(r.Enum)).Append(",\n");
		stringBuilder.Append("  \"member\": ").Append(Pack.Q(r.Member)).Append(",\n");
		stringBuilder.Append("  \"name\": ").Append(Pack.Q(r.Name)).Append(",\n");
		stringBuilder.Append("  \"title\": ").Append(Pack.Q(r.Title)).Append(",\n");
		stringBuilder.Append("  \"intro\": [");
		for (int i = 0; i < r.Intro.Count; i++)
		{
			if (i > 0)
			{
				stringBuilder.Append(", ");
			}
			stringBuilder.Append(Pack.Q(r.Intro[i]));
		}
		stringBuilder.Append("],\n");
		stringBuilder.Append("  \"portraits\": [");
		for (int j = 0; j < r.Portraits.Count; j++)
		{
			if (j > 0)
			{
				stringBuilder.Append(", ");
			}
			stringBuilder.Append("{\"expr\": ").Append(Pack.Q(r.Portraits[j].Expr)).Append(", \"address\": ")
				.Append(Pack.Q(r.Portraits[j].Address))
				.Append("}");
		}
		stringBuilder.Append("]\n}\n");
		return stringBuilder.ToString();
	}

	internal string Report()
	{
		return (Diag.Count <= 0) ? string.Empty : string.Join("\n", Diag.ToArray());
	}
}
