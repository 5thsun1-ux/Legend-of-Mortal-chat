using System;
using System.Collections;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

using Object = UnityEngine.Object;
namespace LOMExtract;

internal sealed class AssetSource
{
	internal readonly List<string[]> Inventory = new List<string[]>();

	internal readonly List<string[]> AddressEntries = new List<string[]>();

	internal readonly List<Object> CharacterData = new List<Object>();

	internal readonly List<string> Diag = new List<string>();

	internal void Scan()
	{
		Object[] array = GameBridge.FindObjectsAll(typeof(ScriptableObject));
		Diag.Add("로드된 ScriptableObject " + array.Length + "개");
		Dictionary<string, int> dictionary = new Dictionary<string, int>(StringComparer.Ordinal);
		Dictionary<string, List<string>> dictionary2 = new Dictionary<string, List<string>>(StringComparer.Ordinal);
		Dictionary<string, bool> dictionary3 = new Dictionary<string, bool>(StringComparer.Ordinal);
		foreach (Object val in array)
		{
			if (val == (Object)null)
			{
				continue;
			}
			string name = ((object)val).GetType().Name;
			dictionary.TryGetValue(name, out var value);
			dictionary[name] = value + 1;
			if (!dictionary2.TryGetValue(name, out var value2))
			{
				value2 = (dictionary2[name] = new List<string>());
			}
			if (value2.Count < 3 && !string.IsNullOrEmpty(val.name))
			{
				value2.Add(val.name);
			}
			dictionary3.TryGetValue(name, out var value3);
			if (!value3)
			{
				dictionary3[name] = true;
				if (name.IndexOf("AddressableCollectionData", StringComparison.OrdinalIgnoreCase) >= 0)
				{
					ReadAddressables(val);
				}
			}
			if (name == "StoryCharacterData")
			{
				CharacterData.Add(val);
			}
		}
		List<KeyValuePair<string, int>> list2 = new List<KeyValuePair<string, int>>(dictionary);
		list2.Sort((KeyValuePair<string, int> a, KeyValuePair<string, int> b) => b.Value.CompareTo(a.Value));
		for (int num = 0; num < list2.Count; num++)
		{
			dictionary2.TryGetValue(list2[num].Key, out var value4);
			Inventory.Add(new string[3]
			{
				list2[num].Key,
				list2[num].Value.ToString(),
				(value4 != null) ? string.Join(", ", value4.ToArray()) : string.Empty
			});
		}
		Diag.Add("종류 " + dictionary.Count + " · 주소 키 " + AddressEntries.Count + " · 캐릭터 데이터 " + CharacterData.Count);
	}

	private void ReadAddressables(object collection)
	{
		object obj = GameBridge.Member(collection, "Data");
		if (obj == null)
		{
			obj = GameBridge.Member(collection, "_data");
		}
		if (!(obj is IEnumerable enumerable))
		{
			Diag.Add("AddressableCollectionData.Data 없음");
			return;
		}
		int num = 0;
		try
		{
			foreach (object item in enumerable)
			{
				if (item == null)
				{
					continue;
				}
				string text = GameBridge.Member(item, "Key") as string;
				string text2 = GameBridge.Member(item, "AddressKey") as string;
				string text3 = string.Empty;
				object obj2 = GameBridge.Member(item, "_localeEntries");
				if (obj2 is IEnumerable enumerable2)
				{
					StringBuilder stringBuilder = new StringBuilder();
					int num2 = 0;
					foreach (object item2 in enumerable2)
					{
						if (item2 == null)
						{
							continue;
						}
						string value = GameBridge.Member(item2, "Lang") as string;
						string value2 = GameBridge.Member(item2, "AddressKey") as string;
						if (!string.IsNullOrEmpty(value2))
						{
							if (num2 > 0)
							{
								stringBuilder.Append(';');
							}
							stringBuilder.Append(value).Append('=').Append(value2);
							num2++;
						}
					}
					text3 = stringBuilder.ToString();
				}
				AddressEntries.Add(new string[3]
				{
					text ?? string.Empty,
					text2 ?? string.Empty,
					text3
				});
				if (++num <= 200000)
				{
					continue;
				}
				break;
			}
		}
		catch (Exception ex)
		{
			GameBridge.Fail("주소 키 순회", ex);
		}
	}

	internal string Report()
	{
		StringBuilder stringBuilder = new StringBuilder();
		for (int i = 0; i < Diag.Count; i++)
		{
			stringBuilder.Append(Diag[i]).Append('\n');
		}
		stringBuilder.Append("── 로드된 ScriptableObject 종류 ──\n");
		for (int j = 0; j < Inventory.Count && j < 60; j++)
		{
			stringBuilder.Append("  ").Append(Inventory[j][0]).Append(" ×")
				.Append(Inventory[j][1])
				.Append("  (")
				.Append(Inventory[j][2])
				.Append(")\n");
		}
		if (AddressEntries.Count > 0)
		{
			stringBuilder.Append("── 주소 키 샘플 ──\n");
			for (int k = 0; k < AddressEntries.Count && k < 15; k++)
			{
				stringBuilder.Append("  ").Append(AddressEntries[k][0]).Append(" → ")
					.Append(AddressEntries[k][1])
					.Append('\n');
			}
		}
		return stringBuilder.ToString();
	}
}
