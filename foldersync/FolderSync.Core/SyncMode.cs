namespace FolderSync.Core;

// Поведение sync-папки.
public enum SyncMode
{
	// Склад: только добавляем и обновляем, лишнее в sync-папке не трогаем.
	// Это режим по умолчанию: удаление файлов из архива — слишком опасная операция.
	Store,

	// Зеркало: sync-папка становится точной копией мастера, лишнее удаляется.
	// Включается вручную на конкретной связи и требует предпросмотра.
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
