using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.AddressableAssets.ResourceLocators;
using UnityEngine.ResourceManagement.AsyncOperations;

namespace LOMChat;

// 초상화: 게임 원본 Addressables 키 "Assets/__Project/Images/Characters/<폴더>/<표정>.png".
// 커피모드 Gallery와 동일한 소스로, 폴더 목록은 런타임에 ResourceLocators에서 스캔한다(추출 파일 불필요).
internal sealed class Portraits
{
	internal Action<string> Diag;

	private const string Root = "Assets/__Project/Images/Characters/";

	private readonly Dictionary<string, List<string>> _folders = new Dictionary<string, List<string>>(StringComparer.Ordinal);

	// 표정파일명(정규화) → 폴더. artist1_normal 처럼 id가 곧 표정파일인 일반 인물 매핑용.
	private readonly Dictionary<string, string> _byMood = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

	// 스캔한 실제 키 중 «id_표정.png» 형태(artist1_normal 등): "id|표정" → 정확한 Addressables 주소.
	private readonly Dictionary<string, string> _idAddr = new Dictionary<string, string>(StringComparer.Ordinal);

	private readonly Dictionary<string, Sprite> _sprites = new Dictionary<string, Sprite>(StringComparer.Ordinal);

	private readonly Dictionary<string, AsyncOperationHandle<Sprite>> _handles = new Dictionary<string, AsyncOperationHandle<Sprite>>(StringComparer.Ordinal);

	private readonly HashSet<string> _missing = new HashSet<string>(StringComparer.Ordinal);

	private bool _scanned;

	// 0.59.5 — 게임 «공용 아트» 폴백: 전용 초상 폴더가 없지만 게임이 공용 일러스트를 쓰는 인물(id → 폴더).
	//   출처: BepInEx\LOM_SpeakerPortrait_Config.txt(커니 Combined Addon 추출본)의 5번째 열(에셋 경로). 파일이 없으면 폴백 없음.
	private readonly Dictionary<string, string> _sharedFolder = new Dictionary<string, string>(StringComparer.Ordinal);

	// 공용 아트 정확한 주소: "id|표정" → 에셋 경로(예: special827|normal → Trainee_嵩山弟子/trainee3_normal.png).
	private readonly Dictionary<string, string> _sharedAddr = new Dictionary<string, string>(StringComparer.Ordinal);

	private bool _sharedLoaded;

	// 0.59.17 — «지목 지도»(ground truth): pack\portraits.txt = 게임 StoryCharacterConfig에서 뽑은
	//   화자 id → (표정 → 정확한 파일) 표. 대명사 계열은 한 폴더에 여러 사람 그림이 섞여 있어
	//   (Women/, Stranger/, Hero_少俠/… 99개 폴더) 폴더만 골라 normal.png를 찍으면 남의 얼굴이 나온다.
	//   이 표를 우선 쓰면 그 사람이 실제로 «자기 대사에서» 쓰이는 파일만 골라 쓴다.
	//   반환 키는 «folder|id» 결합형 — Moods/Get이 '|' 뒤 id로 그 사람의 표정 목록·파일을 따로 고른다.
	internal string PackRoot;

	private string _truthPackRoot;

	private bool _truthLoadTried;

	private DateTime _truthMtime;

	internal int TruthVersion { get; private set; }

	private readonly Dictionary<string, List<KeyValuePair<string, string>>> _truth = new Dictionary<string, List<KeyValuePair<string, string>>>(StringComparer.Ordinal);

	private readonly Dictionary<string, string> _truthNormal = new Dictionary<string, string>(StringComparer.Ordinal);

	// 초상 보충 추출이 portraits.txt를 새로 쓴 뒤 강제 재로드(0.60.21).
	internal void ReloadTruth()
	{
		_truthLoadTried = false;
		LoadTruth();
	}

	private void LoadTruth()
	{
		string root = PackRoot ?? string.Empty;
		// 파일이 새로 쓰였으면(보충 추출·재추출) 캐시를 깨고 다시 읽는다 — 빈 파일로 로드된 채
		//   세션 내내 휴리스틱에 머무는 것을 막는다.
		DateTime mtime = DateTime.MinValue;
		try
		{
			string probe = Path.Combine(root, "portraits.tsv");
			if (!File.Exists(probe))
			{
				probe = Path.Combine(root, "portraits.txt");
			}
			if (File.Exists(probe))
			{
				mtime = File.GetLastWriteTimeUtc(probe);
			}
		}
		catch
		{
		}
		if (_truthLoadTried && root == _truthPackRoot && mtime == _truthMtime)
		{
			return;
		}
		_truthPackRoot = root;
		_truthMtime = mtime;
		_truthLoadTried = true;
		TruthVersion++; // 지목 지도 갱신 — 그룹 해소 캐시 무효화 신호
		_truth.Clear();
		_truthNormal.Clear();
		try
		{
			if (root.Length == 0)
			{
				return;
			}
			// 추출기는 portraits.tsv를 쓴다(0.60.21부터 .txt도 함께). 둘 중 있는 쪽을 읽는다.
			string p = Path.Combine(root, "portraits.tsv");
			if (!File.Exists(p))
			{
				p = Path.Combine(root, "portraits.txt");
			}
			if (!File.Exists(p))
			{
				Diag?.Invoke("[초상] portraits.tsv/txt 없음 — 지목 지도 없이 휴리스틱만");
				return;
			}
			int ids = 0;
			int rows = 0;
			bool first = true;
			foreach (string line in File.ReadLines(p, Encoding.UTF8))
			{
				string s = first ? line.TrimStart('\uFEFF') : line;
				first = false;
				if (s.Length == 0 || s[0] == '#')
				{
					continue;
				}
				string[] cols = s.Split('\t');
				if (cols.Length < 3)
				{
					continue;
				}
				string id = cols[0].Trim();
				string mood = cols[1].Trim();
				string addr = cols[2].Trim();
				if (id.Length == 0 || mood.Length == 0 || !addr.StartsWith(Root, StringComparison.Ordinal) || !addr.EndsWith(".png", StringComparison.Ordinal))
				{
					continue;
				}
				List<KeyValuePair<string, string>> lst;
				if (!_truth.TryGetValue(id, out lst))
				{
					lst = new List<KeyValuePair<string, string>>();
					_truth[id] = lst;
					ids++;
				}
				bool dup = false;
				for (int i = 0; i < lst.Count; i++)
				{
					if (lst[i].Key == mood)
					{
						dup = true;
						break;
					}
				}
				if (!dup)
				{
					lst.Add(new KeyValuePair<string, string>(mood, addr)); // 게임 목록 순서 보존
					rows++;
				}
			}
			foreach (KeyValuePair<string, List<KeyValuePair<string, string>>> kv in _truth)
			{
				string best = null;
				foreach (KeyValuePair<string, string> mm in kv.Value)
				{
					if (mm.Key == "normal")
					{
						best = mm.Value;
						break;
					}
					if (best == null && mm.Key.IndexOf("normal", StringComparison.OrdinalIgnoreCase) >= 0)
					{
						best = mm.Value;
					}
				}
				_truthNormal[kv.Key] = best ?? kv.Value[0].Value;
			}
			Diag?.Invoke("[초상] 지목 지도 " + rows + "파일 · " + ids + "명 로드(pack portraits.txt)");
		}
		catch
		{
		}
	}

	private static string MoodKey(string addr)
	{
		string rel = addr.Substring(Root.Length);
		int si = rel.IndexOf('/');
		if (si < 0)
		{
			return null;
		}
		return rel.Substring(si + 1, rel.Length - si - 5); // 접미 «.png» 제거
	}

	internal void LoadSharedArt()
	{
		if (_sharedLoaded)
		{
			return;
		}
		_sharedLoaded = true;
		try
		{
			// 외부 파일(커피 애드온 추출본)이 있으면 우선, 없으면 DLL 내장 리소스로 쓴다 — DLL 단독 설치로도 연결되게.
			string cfg = Path.Combine(Directory.GetParent(BepInEx.Paths.ConfigPath).FullName, "LOM_SpeakerPortrait_Config.txt");
			IEnumerable<string> lines = null;
			string source = null;
			if (File.Exists(cfg))
			{
				lines = File.ReadLines(cfg, Encoding.UTF8);
				source = "외부 파일";
			}
			else
			{
				using (Stream embedded = System.Reflection.Assembly.GetExecutingAssembly().GetManifestResourceStream("LOMChat.LOM_SpeakerPortrait_Config.txt"))
				{
					if (embedded != null)
					{
						lines = new StreamReader(embedded, Encoding.UTF8).ReadToEnd().Split('\n');
						source = "DLL 내장";
					}
				}
			}
			if (lines == null)
			{
				return;
			}
			int num = 0;
			foreach (string rawLine in lines)
			{
				string line = rawLine.TrimEnd('\r');
				if (line.Length == 0 || line[0] == '#')
				{
					continue;
				}
				string[] cols = line.Split('\t');
				if (cols.Length < 5)
				{
					continue;
				}
				string id = cols[0].Trim();
				int ci = cols[4].IndexOf("Images/Characters/", StringComparison.Ordinal);
				if (ci < 0)
				{
					continue;
				}
				string rest = cols[4].Substring(ci + 18);
				int si = rest.IndexOf('/');
				if (si <= 0 || id.Length == 0)
				{
					continue;
				}
				string folder = rest.Substring(0, si);
				if (folder.Length > 0 && !_sharedFolder.ContainsKey(id))
				{
					_sharedFolder[id] = folder;
					num++;
				}
				// mood(3번째 열) → 정확한 에셋 주소(5번째 열). 첫 등장 우선.
				if (cols.Length >= 5 && !string.IsNullOrEmpty(cols[3].Trim()) && !_sharedAddr.ContainsKey(id + "|" + cols[3].Trim()))
				{
					_sharedAddr[id + "|" + cols[3].Trim()] = cols[4].Trim();
				}
			}
			Diag?.Invoke("[초상] 공용 아트 매핑 " + num + "건 로드(" + source + " · 폴백 전용)");
		}
		catch
		{
		}
	}

	private bool _diagLogged;

	private bool _initRequested;

	internal int KeyCount { get; private set; }

	internal int FolderCount => _folders.Count;

	internal bool Scanned => _scanned;

	// Addressables 초기화가 끝난 뒤 성공하면 true. 매 프레임 불러도 싸다(성공 후 즉시 반환).
	internal void Scan()
	{
		if (_scanned)
		{
			return;
		}
		try
		{
			IEnumerable<IResourceLocator> locators = Addressables.ResourceLocators;
			if (locators == null)
			{
				if (!_initRequested)
				{
					_initRequested = true; // 타이틀 화면에서는 아직 초기화 전일 수 있다 — 한 번 깨우고 재시도
					try
					{
						Addressables.InitializeAsync();
					}
					catch
					{
					}
				}
				return;
			}
			foreach (IResourceLocator locator in locators)
			{
				foreach (object key in locator.Keys)
				{
					if (!(key is string text) || !text.StartsWith(Root, StringComparison.Ordinal) || !text.EndsWith(".png", StringComparison.Ordinal))
					{
						continue;
					}
					string[] array = text.Substring(Root.Length).Split('/');
					if (array.Length < 2)
					{
						continue;
					}
					string folder = array[0];
					string mood = string.Join("/", array, 1, array.Length - 1);
					mood = mood.Substring(0, mood.Length - 4);
					if (!_folders.TryGetValue(folder, out var list))
					{
						list = new List<string>();
						_folders[folder] = list;
					}
					if (!list.Contains(mood))
					{
						list.Add(mood);
					}
					_byMood[mood.Replace("_", "").ToLowerInvariant()] = folder;
					// 파일명이 id_표정.png면 id|표정 → 실제 주소로 기록(대부분은 bare 표정 파일이라 폴더+표정으로 찾는다).
					int us = mood.LastIndexOf('_');
					if (us > 0 && array.Length >= 2)
					{
						string idPart = mood.Substring(0, us);
						string moodPart = mood.Substring(us + 1);
						_idAddr[idPart + "|" + moodPart] = text;
					}
					KeyCount++;
				}
			}
			if (KeyCount > 0)
			{
				_scanned = true;
				Diag?.Invoke("[초상] 원본 폴더 " + _folders.Count + "개 · 키 " + KeyCount + "개 스캔");
			}
			else
			{
				if (!_initRequested)
				{
					_initRequested = true; // 로케이터는 있으나 카탈로그가 비어 있음 — 초기화 후 재시도
					try
					{
						Addressables.InitializeAsync();
					}
					catch
					{
					}
				}
				if (!_diagLogged)
				{
					_diagLogged = true;
					Diag?.Invoke("[초상] Addressables 키 0개 — 아직 미준비(재시도 중)");
				}
			}
		}
		catch (Exception ex)
		{
			if (!_diagLogged)
			{
				_diagLogged = true;
				Diag?.Invoke("[초상] 스캔 예외: " + ex.Message);
			}
		}
	}

	// 공유 아트 설정에서 그 id의 표정(mood)이 어떤 파일 이름으로 찍히는지(예: special805|special1 → special2).
	internal string SharedFileMood(string id, string mood)
	{
		string addr;
		if (_sharedAddr.TryGetValue(id + "|" + mood, out addr))
		{
			string file = addr.Substring(addr.LastIndexOf('/') + 1);
			return file.EndsWith(".png", StringComparison.Ordinal) ? file.Substring(0, file.Length - 4) : file;
		}
		return mood;
	}

	// 그 id의 공용 아트 설정 표정 이름들(파일이 다른 표정도 포함) — 순환 슬롯용. normal 먼저.
	internal List<string> SharedMoodsFor(string id)
	{
		LoadSharedArt();
		List<string> list = new List<string>();
		foreach (KeyValuePair<string, string> kv in _sharedAddr)
		{
			if (kv.Key.StartsWith(id + "|", StringComparison.Ordinal))
			{
				string mood = kv.Key.Substring(id.Length + 1);
				if (!list.Contains(mood)) list.Add(mood);
			}
		}
		list.Sort(delegate(string a, string b)
		{
			if (a == "normal") return -1;
			if (b == "normal") return 1;
			return string.Compare(a, b, StringComparison.Ordinal);
		});
		return list;
	}

	// 그 id가 그 표정을 «실제로» 가진 파일 주소. 스캔/공용 매핑으로 확인되는 것만 반환, 없으면 null.
	private string RealAddress(string id, string folder, string mk)
	{
		string addr;
		if (_sharedAddr.TryGetValue(id + "|" + mk, out addr))
		{
			return addr;
		}
		if (_idAddr.TryGetValue(id + "|" + mk, out addr))
		{
			return addr;
		}
		string alias = DaoshiAlias(id);
		if (alias != id && _idAddr.TryGetValue(alias + "|" + mk, out addr))
		{
			return addr;
		}
		List<string> scanned;
		if (_folders.TryGetValue(folder, out scanned))
		{
			string flat = id.Replace("_", string.Empty);
			string norm = StripLeadingZeros(id); // trainee010 → trainee10 (파일명은 0 패딩 없음)
			string[] forms = new string[10] { mk, StripTrailingDigit(mk), id + "_" + mk, id + "_" + StripTrailingDigit(mk), flat + "_" + mk, flat + "_" + StripTrailingDigit(mk), norm + "_" + mk, norm + "_" + StripTrailingDigit(mk), alias + "_" + mk, alias + "_" + StripTrailingDigit(mk) };
			foreach (string form in forms)
			{
				if (scanned.Contains(form))
				{
					return Root + folder + "/" + form + ".png";
				}
			}
		}
		return null;
	}

	internal List<string> Moods(string key)
	{
		if (key == null)
		{
			return new List<string>();
		}
		int bar = key.IndexOf('|');
		if (bar > 0)
		{
			// 결합 키(folder|id1,id2,…): 병합된 인물의 «자기 표정 파일»만 합집합 — 공용 폴더에서 남의 얼굴이 섞이지 않는다.
			//   대표 id의 표정을 먼저, 나머지 id의 표정은 대표에 없는 것만 뒤에 붙인다.
			string folder = key.Substring(0, bar);
			// 지목 지도는 Lua에서 «호출된» 표정이 전부다 — 실제 파일이 없는 표정(공용 매핑에서
			//   같은 파일로 합쳐지거나 아예 없는 것)까지 넣으면 버튼을 눌렀을 때 빈 박스가 된다.
			//   스캔한 실제 키로 존재가 확인되는 표정만, 같은 파일로 합쳐지는 중복은 하나로 남긴다.
			List<string> own = new List<string>();
			HashSet<string> seenReal = new HashSet<string>(StringComparer.Ordinal);
			foreach (string id in key.Substring(bar + 1).Split(','))
			{
				List<KeyValuePair<string, string>> lst;
				if (!_truth.TryGetValue(id, out lst))
				{
					continue;
				}
				foreach (KeyValuePair<string, string> mm in lst)
				{
					string mk = MoodKey(mm.Value);
					if (mk == null || own.Contains(mk))
					{
						continue;
					}
					string real = RealAddress(id, folder, mk);
					if (real == null || !seenReal.Add(real))
					{
						continue; // 존재하지 않는 표정, 또는 이미 같은 파일인 표정
					}
					own.Add(mk);
				}
			}
			if (own.Count > 0)
			{
				return own;
			}
			// 지목 표정이 하나도 실제 파일로 안 이어지면 폴더의 bare 표정만(접두 파일은 남의 것).
			List<string> bare = new List<string>();
			List<string> scanned;
			if (_folders.TryGetValue(folder, out scanned))
			{
				foreach (string f in scanned)
				{
					if (!f.Contains("_") && !bare.Contains(f))
					{
						bare.Add(f);
					}
				}
			}
			return bare;
		}
		if (_folders.TryGetValue(key, out var list))
		{
			return list;
		}
		return new List<string>();
	}

	public static int DefaultMoodIndex(List<string> moods)
	{
		for (int i = 0; i < moods.Count; i++)
		{
			if (moods[i] == "normal")
			{
				return i;
			}
		}
		for (int j = 0; j < moods.Count; j++)
		{
			if (moods[j].IndexOf("normal", StringComparison.OrdinalIgnoreCase) >= 0)
			{
				return j;
			}
		}
		return 0;
	}

	// 합친 그룹용: 첫 id(BaseId, 예: 화중선)의 실제 폴더를 먼저 쓰고, 그다음 지목 지도 합집합으로 표정을 뽑는다.
	internal string ResolveFirst(List<string> ids, Dictionary<string, string> cnNames)
	{
		if (ids == null || ids.Count == 0 || !_scanned)
		{
			return null;
		}
		LoadSharedArt();
		LoadTruth();
		List<string> cns = new List<string>();
		if (cnNames != null)
		{
			foreach (string id in ids)
			{
				string cn;
				if (cnNames.TryGetValue(id, out cn) && !string.IsNullOrEmpty(cn) && cn.Length >= 2 && !cns.Contains(cn))
				{
					cns.Add(cn);
				}
			}
		}
		string firstFolder = ResolveOne(ids[0], cns, cnNames);
		if (firstFolder == null)
		{
			return Resolve(ids, cnNames);
		}
		List<string> truthIds = new List<string>();
		if (!truthIds.Contains(ids[0]))
		{
			truthIds.Add(ids[0]);
		}
		foreach (string idE in ids)
		{
			if (!string.IsNullOrEmpty(idE) && _truth.ContainsKey(idE) && !truthIds.Contains(idE))
			{
				truthIds.Add(idE);
			}
		}
		return firstFolder + "|" + string.Join(",", truthIds.ToArray());
	}

	// 후보 id 목록(가문 기반 id 우선 → 멤버 대사순)으로 폴더를 찾는다.
	// 0.59.17 — 먼저 «지목 지도»(pack portraits.txt): 그 사람이 자기 대사에서 실제로 쓰는 파일로 간다.
	internal string Resolve(List<string> ids, Dictionary<string, string> cnNames)
	{
		if (!_scanned)
		{
			return null;
		}
		LoadSharedArt(); // 0.59.5 — 공용 아트 매핑(최초 1회)
		LoadTruth(); // 0.59.17 — 지목 지도(팩 루트가 바뀌면 재로딩)
		List<string> cns = new List<string>();
		if (cnNames != null && ids != null)
		{
			foreach (string id in ids)
			{
				if (cnNames.TryGetValue(id, out var cn) && !string.IsNullOrEmpty(cn) && cn.Length >= 2 && !cns.Contains(cn))
				{
					cns.Add(cn);
				}
			}
		}
		if (ids != null)
		{
			// 지목 지도는 «그 id가 쓰는 표정 목록»만으로 쓴다. Lua 인자(special202)는 카탈로그 폴더가
			//   아니라서 지목 주소(Characters/special202/normal.png)는 실제로 존재하지 않는다 —
			//   실제 폴더는 ResolveOne(스캔 매핑)으로 찾고, 표정은 truth id들 합집합으로 Moods/Get이 고른다.
			List<string> truthIds = new List<string>();
			foreach (string idE in ids)
			{
				if (!string.IsNullOrEmpty(idE) && _truth.ContainsKey(idE) && !truthIds.Contains(idE))
				{
					truthIds.Add(idE);
				}
			}
			if (truthIds.Count > 0)
			{
				foreach (string idE in truthIds)
				{
					string folder = ResolveOne(idE, cns, cnNames);
					if (folder != null)
					{
						return folder + "|" + string.Join(",", truthIds.ToArray());
					}
				}
			}
		}
		if (ids != null)
		{
			foreach (string id2 in ids)
			{
				string folder2 = ResolveOne(id2, cns, cnNames);
				if (folder2 != null)
				{
					return folder2;
				}
			}
		}
		return null;
	}

	private string ResolveOne(string id, List<string> groupCn, Dictionary<string, string> cnNames)
	{
		if (string.IsNullOrEmpty(id))
		{
			return null;
		}
		if (id == "sister1" && _folders.ContainsKey("Sister"))
		{
			return "Sister";
		}
		// 게임 공용 아트 매핑(커피 애드온 추출본)이 있으면 그 폴더가 정답 — trainee3(당문)·trainee493(성설)
		//   처럼 «id_표정» 파일명이 여러 폴더에 있는 경우 _byMood가 엉뚱한 폴더를 고르므로 먼저 본다.
		string sharedEarly;
		if (_sharedFolder.TryGetValue(id, out sharedEarly) && _folders.ContainsKey(sharedEarly))
		{
			return sharedEarly;
		}
		// 제자 계열: 같은 trainee<N>_normal.png 파일이 문파 폴더마다 있어 _byMood(마지막 스캔 승자)는 엉뚱한 폴더를 고른다.
		//   id 구간 → 문파 공유 폴더를 직접 매핑한다(파일명은 trainee<N>/traineegirl<N>_normal.png).
		string text = id.ToLowerInvariant();
		Match tMatch = Regex.Match(text, "^trainee_girl(\\d+)$");
		if (tMatch.Success)
		{
			string gf = (tMatch.Groups[1].Value == "4") ? "Trainee_唐嬌嬌" : "TraineeGirl_唐門女弟子";
			if (_folders.ContainsKey(gf))
			{
				return gf;
			}
		}
		else if ((tMatch = Regex.Match(text, "^trainee(\\d+)$")).Success)
		{
			int n = int.Parse(tMatch.Groups[1].Value);
			string sf = (n >= 1 && n <= 14) ? "Trainee_唐門弟子"
				: (n >= 101 && n <= 104) ? "Trainee_南宮家丁"
				: (n >= 111 && n <= 113) ? "Trainee_滄幫弟子"
				: (n >= 201 && n <= 227) ? "Trainee_飛天弟子"
				: (n >= 301 && n <= 305) ? "Trainee_點蒼弟子"
				: (n >= 311 && n <= 315) ? "Trainee_青城弟子"
				: (n >= 321 && n <= 324) ? "Trainee_峨嵋弟子"
				: (n >= 331 && n <= 335) ? "Trainee_嵩山弟子"
				: (n >= 341 && n <= 345) ? "Trainee_全真弟子"
				: (n >= 361 && n <= 371) ? "Trainee_嶺南弟子"
				: (n >= 491 && n <= 496) ? "Trainee_錦香弟子" : null;
			if (sf != null && _folders.ContainsKey(sf))
			{
				return sf;
			}
		}
		// 청성파 장로: daoshi311/312/313 → Trainee_青城弟子의 daoshi1/2/3_normal.png.
		Match dMatch = Regex.Match(text, "^daoshi(\\d{3})$");
		if (dMatch.Success)
		{
			string alias = "daoshi" + dMatch.Groups[1].Value[dMatch.Groups[1].Value.Length - 1];
			if (_byMood.TryGetValue(alias + "normal", out var df))
			{
				return df;
			}
		}
		// 일반인: artist1 → Artist_江湖拳師/artist1_normal, mom1 → Female_女路人/mom1_normal
		if (_byMood.TryGetValue(id.Replace("_", "").ToLowerInvariant() + "normal", out var f0))
		{
			return f0;
		}
		List<string> candidates = null;
		Match match;
		if ((match = Regex.Match(text, "^girl(\\d+)$")).Success)
		{
			candidates = FoldersWithPrefix("Girl" + match.Groups[1].Value + "_");
		}
		else if ((match = Regex.Match(text, "^brother(\\d+)$")).Success)
		{
			string key = "Brother" + match.Groups[1].Value;
			candidates = _folders.ContainsKey(key) ? new List<string> { key } : FoldersWithPrefix(key);
		}
		else if (text == "master")
		{
			candidates = _folders.ContainsKey("Master") ? new List<string> { "Master" } : null;
		}
		else if (text == "player" || text.StartsWith("player_", StringComparison.Ordinal))
		{
			candidates = FoldersWithPrefix("Player_");
			if (candidates.Contains("Player_主角"))
			{
				return "Player_主角";
			}
		}
		else if ((match = Regex.Match(text, "^special(\\d+)")).Success && (match.Length == text.Length || text[match.Length] == '_'))
		{
			// 폴더 번호는 0 패딩(Special_001_劉顎) — 앞의 0을 무시해 매칭.
			string num = match.Groups[1].Value.TrimStart('0');
			if (num.Length == 0)
			{
				num = "0";
			}
			candidates = FoldersMatching("^Special_0*" + num + "(_|$)");
		}
		if (candidates != null && candidates.Count != 0)
		{
			return Prefer(candidates, groupCn);
		}
		if (cnNames != null && cnNames.TryGetValue(id, out var cn) && !string.IsNullOrEmpty(cn))
		{
			foreach (string folder in _folders.Keys)
			{
				if (folder.EndsWith("_" + cn, StringComparison.Ordinal))
				{
					return folder;
				}
			}
		}
		// 0.59.5 — 공용 아트 폴백: 게임이 이 인물에 «공용 일러스트»를 배정했으면 그 폴더를 쓴다(표시만 공유, 그룹 분리는 그대로).
		string shared;
		if (_sharedFolder.TryGetValue(id, out shared) && _folders.ContainsKey(shared))
		{
			return shared;
		}
		return null;
	}

	private List<string> FoldersWithPrefix(string prefix)
	{
		List<string> list = new List<string>();
		foreach (string key in _folders.Keys)
		{
			if (key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
			{
				list.Add(key);
			}
		}
		return list;
	}

	private List<string> FoldersMatching(string pattern)
	{
		List<string> list = new List<string>();
		foreach (string key in _folders.Keys)
		{
			if (Regex.IsMatch(key, pattern))
			{
				list.Add(key);
			}
		}
		return list;
	}

	// 여러 폴더면 중국어 이름이 들어 있는 것을 우선, 그다음 짧은(원형) 폴더.
	private static string Prefer(List<string> candidates, List<string> groupCn)
	{
		foreach (string candidate in candidates)
		{
			foreach (string cn in groupCn)
			{
				if (candidate.Contains(cn))
				{
					return candidate;
				}
			}
		}
		string best = candidates[0];
		foreach (string candidate2 in candidates)
		{
			if (candidate2.Length < best.Length)
			{
				best = candidate2;
			}
		}
		return best;
	}

	internal Sprite Get(string key, string mood)
	{
		if (key == null || string.IsNullOrEmpty(mood))
		{
			return null;
		}
		// 후보 주소 체인: 실제 파일은 «실폴더/표정.png»(bare, 다수) 또는 «id_표정.png»이고,
		//   표정 이름도 Lua 표정(nervous1)과 파일 표정(nervous)이 어긋나므로 순서대로 시도한다.
		List<string> candidates = new List<string>();
		int bar = key.IndexOf('|');
		if (bar > 0)
		{
			string folder = key.Substring(0, bar);
			foreach (string id in key.Substring(bar + 1).Split(','))
			{
				string addr;
				if (_sharedAddr.TryGetValue(id + "|" + mood, out addr))
				{
					AddCandidate(candidates, addr); // 공용 아트(강란→trainee3 등) — 정확한 파일이 곧 정답
				}
				if (_idAddr.TryGetValue(id + "|" + mood, out addr))
				{
					AddCandidate(candidates, addr);
				}
				string alias = DaoshiAlias(id);
				if (alias != id && _idAddr.TryGetValue(alias + "|" + mood, out addr))
				{
					AddCandidate(candidates, addr);
				}
				AddCandidate(candidates, Root + folder + "/" + id + "_" + mood + ".png");
				AddCandidate(candidates, Root + folder + "/" + StripLeadingZeros(id) + "_" + mood + ".png");
				AddCandidate(candidates, Root + folder + "/" + id.Replace("_", string.Empty) + "_" + mood + ".png");
				AddCandidate(candidates, Root + folder + "/" + StripLeadingZeros(id.Replace("_", string.Empty)) + "_" + mood + ".png");
				AddCandidate(candidates, Root + folder + "/" + mood + ".png");
				AddCandidate(candidates, Root + folder + "/" + StripTrailingDigit(mood) + ".png");
				// 지목 주소(Characters/<id>/<mood>.png)는 카탈로그에 없을 때가 대부분이지만, 있으면 그게 정답이다.
				List<KeyValuePair<string, string>> lst;
				if (_truth.TryGetValue(id, out lst))
				{
					foreach (KeyValuePair<string, string> mm in lst)
					{
						if (mm.Key == mood)
						{
							AddCandidate(candidates, mm.Value);
							break;
						}
					}
				}
			}
		}
		else
		{
			AddCandidate(candidates, Root + key + "/" + mood + ".png");
			AddCandidate(candidates, Root + key + "/" + StripTrailingDigit(mood) + ".png");
		}
		foreach (string c in candidates)
		{
			if (_sprites.TryGetValue(c, out var sprite))
			{
				return sprite;
			}
		}
		return LoadCandidate(candidates, 0);
	}

	private static void AddCandidate(List<string> list, string path)
	{
		if (!string.IsNullOrEmpty(path) && !list.Contains(path))
		{
			list.Add(path);
		}
	}

	// daoshi311/312/313 → daoshi1/2/3 (파일명은 Trainee_青城弟子의 daoshi<N>_normal.png).
	private static string DaoshiAlias(string id)
	{
		Match m = Regex.Match(id, "^daoshi(\\d{3})$");
		return m.Success ? ("daoshi" + m.Groups[1].Value[m.Groups[1].Value.Length - 1]) : id;
	}

	// trainee010 → trainee10, trainee_girl06 → trainee_girl6 (파일명은 0 패딩 없음).
	// 숫자 접미사(끝에서 첫 숫자부터) 앞의 0만 떼고, 접미사 자체가 0만이면 그대로 둔다.
	private static string StripLeadingZeros(string id)
	{
		int start = id.Length - 1;
		while (start >= 0 && char.IsDigit(id[start]))
		{
			start--;
		}
		string num = id.Substring(start + 1);
		if (num.Length > 1 && num[0] == '0')
		{
			return id.Substring(0, start + 1) + num.TrimStart('0');
		}
		return id;
	}

	private static string StripTrailingDigit(string mood)
	{
		if (mood.Length > 1 && char.IsDigit(mood[mood.Length - 1]))
		{
			return mood.Substring(0, mood.Length - 1);
		}
		return mood;
	}

	private Sprite LoadCandidate(List<string> candidates, int idx)
	{
		if (idx >= candidates.Count)
		{
			return null;
		}
		string path = candidates[idx];
		if (_sprites.TryGetValue(path, out var sprite))
		{
			return sprite;
		}
		if (_missing.Contains(path))
		{
			return LoadCandidate(candidates, idx + 1);
		}
		try
		{
			AsyncOperationHandle<Sprite> handle;
			if (!_handles.TryGetValue(path, out handle))
			{
				handle = Addressables.LoadAssetAsync<Sprite>((object)path);
				_handles[path] = handle;
				List<string> chain = new List<string>(candidates);
				int next = idx + 1;
				handle.Completed += delegate(AsyncOperationHandle<Sprite> h)
				{
					if (h.Status == AsyncOperationStatus.Succeeded && (UnityEngine.Object)(object)h.Result != (UnityEngine.Object)null)
					{
						_sprites[path] = h.Result;
					}
					else
					{
						_handles.Remove(path);
						// 다음 후보를 바로 시도(표정 이름 어긋남). 전부 실패하면 _missing에 넣어 재시도 폭주를 막는다.
						if (next < chain.Count)
						{
							LoadCandidate(chain, next);
						}
						else
						{
							_missing.Add(path);
							Diag?.Invoke("[초상] 로드 실패: " + path + " · " + h.Status);
						}
					}
				};
			}
			else if (handle.IsDone && handle.Status == AsyncOperationStatus.Succeeded)
			{
				return handle.Result;
			}
		}
		catch (Exception ex)
		{
			Diag?.Invoke("[초상] 동기 로드 예외: " + path + " · " + ex.Message);
			_missing.Add(path);
			return LoadCandidate(candidates, idx + 1);
		}
		return null;
	}
}
