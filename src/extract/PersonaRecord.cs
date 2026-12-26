using System.Collections.Generic;

namespace LOMExtract;

internal sealed class PersonaRecord
{
	internal string Id = string.Empty;

	internal string Enum = string.Empty;

	internal string Member = string.Empty;

	internal string Name = string.Empty;

	internal string Title = string.Empty;

	internal readonly List<string> Intro = new List<string>();

	internal readonly List<PortraitRow> Portraits = new List<PortraitRow>();

	internal bool HasData()
	{
		return Name.Length > 0 || Title.Length > 0 || Intro.Count > 0 || Portraits.Count > 0;
	}
}
