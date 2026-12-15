using System.IO.Enumeration;

namespace FolderSync.Core;

// Правила исключений: служебные папки и мусорные файлы, которые не нужно синхронизировать.
// Пользовательские маски добавляются к встроенным.
public sealed class ExclusionRules
{
	// Встроенные исключения: служебные каталоги репозиториев, мусор ОС и недокачанные файлы.
	private static readonly string[] DefaultPatterns =
	{
		".git", ".svn", ".hg", "node_modules",
		"Thumbs.db", "desktop.ini", ".DS_Store",
		"~$*", "*.tmp", "*.temp", "*.part", "*.crdownload",
		"*.foldersync-*.tmp", "*.foldersync-*.bak"
	};

	private readonly List<string> _patterns;

	public ExclusionRules(IEnumerable<string>? userPatterns = null)
	{
		_patterns = new List<string>(DefaultPatterns);
		if (userPatterns is null)
			return;

		foreach (var pattern in userPatterns)
		{
			if (!string.IsNullOrWhiteSpace(pattern))
				_patterns.Add(pattern.Trim());
		}
	}

	// Проверить относительный путь файла. Маски с '/' (например "build/obj")
	// сравниваются с путём целиком, простые маски — только с именем файла.
	public bool IsExcluded(string relativePath)
	{
		var path = relativePath.Replace('\\', '/');
		var name = GetName(path);

		foreach (var pattern in _patterns)
		{
			if (pattern.Contains('/') || pattern.Contains('\\'))
			{
				var normalized = pattern.Replace('\\', '/');
				if (FileSystemName.MatchesSimpleExpression(normalized, path, ignoreCase: true))
					return true;
			}
			else if (FileSystemName.MatchesSimpleExpression(pattern, name, ignoreCase: true))
			{
				return true;
			}
		}

		return false;
	}

	// Исключена ли папка (по её имени). Маски с путём для папок не поддерживаются.
	public bool IsExcludedDirectory(string relativePath)
	{
		var name = GetName(relativePath);

		foreach (var pattern in _patterns)
		{
			if (pattern.Contains('/') || pattern.Contains('\\'))
				continue;
			if (FileSystemName.MatchesSimpleExpression(pattern, name, ignoreCase: true))
				return true;
		}

		return false;
	}

	private static string GetName(string path)
	{
		var slash = path.LastIndexOfAny(new[] { '/', '\\' });
		return slash < 0 ? path : path[(slash + 1)..];
	}
}
