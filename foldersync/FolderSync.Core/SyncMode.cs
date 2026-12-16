namespace FolderSync.Core;

// Поведение sync-папки. Числовые значения хранятся в links.json — порядок не менять.
public enum SyncMode
{
	// Склад: только добавляем и обновляем, лишнее в sync-папке не трогаем.
	// Выбирается вручную, если архив нельзя терять.
	Store,

	// Зеркало: sync-папка становится точной копией мастера, лишнее удаляется.
	// Режим по умолчанию; для SSH-цели удаление необратимо (без корзины).
	Mirror
}

public static class SyncModeExtensions
{
	public static string ToRussian(this SyncMode mode) => mode switch
	{
		SyncMode.Mirror => "Зеркало",
		_ => "Склад"
	};
}
