using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

using Object = UnityEngine.Object;
namespace LOMExtract;

internal sealed class PortraitSource
{
	internal readonly List<PortraitRow> Rows = new List<PortraitRow>();

	internal readonly List<string> Diag = new List<string>();

	internal void Read()
	{
		Type type = GameBridge.FindType("Mortal.Core.StoryCharacterConfig");
		if (type == null)
		{
			type = GameBridge.FindTypeBySimpleName("StoryCharacterConfig");
		}
		if (type == null)
		{
			Diag.Add("StoryCharacterConfig 타입 없음");
			return;
		}
		Object[] array = GameBridge.FindObjectsAll(type);
		if (array.Length == 0)
		{
			array = GameBridge.FindObjectsAllGeneric(type);
		}
		Diag.Add("StoryCharacterConfig 인스턴스: " + array.Length);
		for (int i = 0; i < array.Length; i++)
		{
			object target = array[i];
			object obj = GameBridge.Member(target, "List");
			if (obj == null)
			{
				obj = GameBridge.Member(target, "_list");
			}
			if (!(obj is IEnumerable enumerable))
			{
				continue;
			}
			int num = 0;
			try
			{
				foreach (object item in enumerable)
				{
					if (item != null)
					{
						num++;
						ReadCharacter(item);
					}
				}
			}
			catch (Exception ex)
			{
				GameBridge.Fail("캐릭터 목록 순회", ex);
			}
			Diag.Add("인스턴스 " + i + " → 캐릭터 " + num + "명");
			if (Rows.Count > 0)
			{
				break;
			}
		}
	}

	private void ReadCharacter(object data)
	{
		string text = null;
		try
		{
			text = GameBridge.Member(data, "Id") as string;
		}
		catch
		{
		}
		if (string.IsNullOrEmpty(text))
		{
			text = GameBridge.FirstString(GameBridge.Member(data, "_mapping"), "value");
		}
		if (string.IsNullOrEmpty(text))
		{
			return;
		}
		object obj2 = GameBridge.Member(data, "PortraitResourceList");
		if (obj2 == null)
		{
			obj2 = GameBridge.Member(data, "_portraitResourceList");
		}
		if (obj2 == null || !(obj2 is IEnumerable enumerable))
		{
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
				PortraitRow portraitRow = new PortraitRow();
				portraitRow.Id = text;
				portraitRow.Address = GameBridge.Member(item, "AddressKey") as string;
				if (portraitRow.Address == null)
				{
					portraitRow.Address = GameBridge.Member(item, "_addressKey") as string;
				}
				object o = GameBridge.Member(item, "Mapping");
				portraitRow.Expr = GameBridge.FirstString(o, "value");
				if (portraitRow.Expr == null)
				{
					portraitRow.Expr = GameBridge.FirstString(item, null);
				}
				object obj3 = GameBridge.Member(item, "Sprite");
				Object val = (Object)((obj3 is Object) ? obj3 : null);
				if (val != (Object)null)
				{
					portraitRow.Asset = val.name;
				}
				if (!string.IsNullOrEmpty(portraitRow.Address) || !string.IsNullOrEmpty(portraitRow.Asset))
				{
					Rows.Add(portraitRow);
					if (++num > 20000)
					{
						break;
					}
				}
			}
		}
		catch (Exception ex)
		{
			GameBridge.Fail("초상화 목록 " + text, ex);
		}
	}

	internal int ReadFrom(List<Object> datas)
	{
		if (datas == null)
		{
			return 0;
		}
		int count = Rows.Count;
		for (int i = 0; i < datas.Count; i++)
		{
			if (!(datas[i] == (Object)null))
			{
				ReadCharacter(datas[i]);
			}
		}
		Diag.Add("StoryCharacterData 직접 읽기: " + datas.Count + "개 → 항목 " + (Rows.Count - count));
		return Rows.Count - count;
	}

	internal List<string> Ids()
	{
		List<string> list = new List<string>();
		HashSet<string> hashSet = new HashSet<string>(StringComparer.Ordinal);
		for (int i = 0; i < Rows.Count; i++)
		{
			if (hashSet.Add(Rows[i].Id))
			{
				list.Add(Rows[i].Id);
			}
		}
		return list;
	}

	internal int CountOf(string id)
	{
		int num = 0;
		for (int i = 0; i < Rows.Count; i++)
		{
			if (Rows[i].Id == id)
			{
				num++;
			}
		}
		return num;
	}

	internal List<PortraitRow> For(string id)
	{
		List<PortraitRow> list = new List<PortraitRow>();
		for (int i = 0; i < Rows.Count; i++)
		{
			if (Rows[i].Id == id)
			{
				list.Add(Rows[i]);
			}
		}
		return list;
	}

	internal string Report()
	{
		HashSet<string> hashSet = new HashSet<string>(StringComparer.Ordinal);
		for (int i = 0; i < Rows.Count; i++)
		{
			hashSet.Add(Rows[i].Id);
		}
		return "초상화 항목 " + Rows.Count + "개 / 캐릭터 " + hashSet.Count + "명\n" + ((Diag.Count <= 0) ? string.Empty : string.Join("\n", Diag.ToArray()));
	}
}
