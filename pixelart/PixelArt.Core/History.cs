namespace PixelArt.Core;

// Одно изменение пикселя: где, как было, как стало. Основа «дешёвой» истории отмены.
public readonly record struct PixelChange(int Index, Argb Before, Argb After);

// Транзакция рисования: одно действие пользователя (штрих кисти, заливка, фигура).
// Запоминает исходный цвет каждого затронутого пикселя, чтобы потом одним куском
// положить изменение в историю. Благодаря этому отмена штриха не копирует весь холст.
public sealed class EditTransaction
{
	private readonly PixelBuffer _buffer;
	private readonly Dictionary<int, Argb> _before = new();
	private string? _title;
	private bool _pending; // нажали, но ещё ничего не нарисовали

	public EditTransaction(PixelBuffer buffer)
	{
		_buffer = buffer ?? throw new ArgumentNullException(nameof(buffer));
	}

	public PixelBuffer Buffer => _buffer;

	public bool HasChanges => _before.Count > 0;

	public int ChangedPixelCount => _before.Count;

	// Записать пиксель в буфер, запомнив его предыдущий цвет.
	public void Paint(int x, int y, Argb color)
	{
		if (!_buffer.InBounds(x, y))
			return;

		var index = _buffer.IndexOf(x, y);
		var current = _buffer[index];
		if (current == color)
			return;

		if (!_before.ContainsKey(index))
			_before[index] = current;

		_buffer[index] = color;
	}

	// Отметить, что действие началось (даже если пиксели не изменились).
	public void MarkStarted(string title)
	{
		_title = title;
		_pending = true;
	}

	// Закрыть транзакцию и получить запись для истории.
	// Возвращает null, если ничего не изменилось.
	public HistoryEntry? Commit(string title)
	{
		_title ??= title;

		if (!HasChanges)
		{
			_pending = false;
			return null;
		}

		var indices = new int[_before.Count];
		var before = new Argb[_before.Count];
		var after = new Argb[_before.Count];

		var i = 0;
		foreach (var pair in _before)
		{
			var now = _buffer[pair.Key];
			if (now == pair.Value)
				continue; // пиксель вернули как было — в истории он не нужен

			indices[i] = pair.Key;
			before[i] = pair.Value;
			after[i] = now;
			i++;
		}

		_before.Clear();
		_pending = false;

		if (i == 0)
			return null;

		if (i != indices.Length)
		{
			Array.Resize(ref indices, i);
			Array.Resize(ref before, i);
			Array.Resize(ref after, i);
		}

		return new PixelEditEntry(_title, indices, before, after);
	}

	// Была ли транзакция открыта, но «пустая» (пользователь просто ткнул в холст).
	public bool IsPending => _pending;
}

// Одна запись истории.
public abstract class HistoryEntry
{
	protected HistoryEntry(string title) => Title = title;

	public string Title { get; }

	public abstract void Undo(PixelBuffer buffer);

	public abstract void Redo(PixelBuffer buffer);

	// Сколько пикселей затронуто (для отладочной информации).
	public abstract int ChangedPixels { get; }
}

// Изменение отдельных пикселей без смены размера холста.
public sealed class PixelEditEntry : HistoryEntry
{
	private readonly int[] _indices;
	private readonly Argb[] _before;
	private readonly Argb[] _after;

	public PixelEditEntry(string title, int[] indices, Argb[] before, Argb[] after)
		: base(title)
	{
		if (indices.Length != before.Length || indices.Length != after.Length)
			throw new ArgumentException("Длины массивов изменения должны совпадать.");

		_indices = indices;
		_before = before;
		_after = after;
	}

	public override int ChangedPixels => _indices.Length;

	public override void Undo(PixelBuffer buffer)
	{
		for (var i = 0; i < _indices.Length; i++)
			buffer[_indices[i]] = _before[i];
	}

	public override void Redo(PixelBuffer buffer)
	{
		for (var i = 0; i < _indices.Length; i++)
			buffer[_indices[i]] = _after[i];
	}
}

// Изменение, меняющее размер холста или всё изображение целиком
// (поворот, отражение, изменение размера, импорт, очистка).
public sealed class StructuralEntry : HistoryEntry
{
	private readonly int _beforeWidth;
	private readonly int _beforeHeight;
	private readonly Argb[] _beforePixels;
	private readonly int _afterWidth;
	private readonly int _afterHeight;
	private readonly Argb[] _afterPixels;

	public StructuralEntry(
		string title,
		int beforeWidth, int beforeHeight, Argb[] beforePixels,
		int afterWidth, int afterHeight, Argb[] afterPixels)
		: base(title)
	{
		if (beforePixels.Length != beforeWidth * beforeHeight)
			throw new ArgumentException("Массив 'before' не соответствует размеру.");
		if (afterPixels.Length != afterWidth * afterHeight)
			throw new ArgumentException("Массив 'after' не соответствует размеру.");

		_beforeWidth = beforeWidth;
		_beforeHeight = beforeHeight;
		_beforePixels = beforePixels;
		_afterWidth = afterWidth;
		_afterHeight = afterHeight;
		_afterPixels = afterPixels;
	}

	// Создать запись по «снимку до» и текущему состоянию буфера.
	public static StructuralEntry CreateFromSnapshot(string title, int beforeWidth, int beforeHeight, Argb[] beforePixels, PixelBuffer current) =>
		new(title, beforeWidth, beforeHeight, beforePixels, current.Width, current.Height, current.ToArray());

	public override int ChangedPixels => Math.Max(_beforePixels.Length, _afterPixels.Length);

	public override void Undo(PixelBuffer buffer) => buffer.Replace(_beforeWidth, _beforeHeight, (Argb[])_beforePixels.Clone());

	public override void Redo(PixelBuffer buffer) => buffer.Replace(_afterWidth, _afterHeight, (Argb[])_afterPixels.Clone());
}

// Стек отмены/повтора на N последних действий.
// Хранит только изменённые пиксели, поэтому память расходуется экономно.
public sealed class HistoryManager
{
	public const int DefaultCapacity = 80;

	private readonly List<HistoryEntry> _entries = new();
	private readonly int _capacity;
	private int _cursor; // сколько записей уже применено

	public HistoryManager(int capacity = DefaultCapacity)
	{
		if (capacity < 1)
			throw new ArgumentOutOfRangeException(nameof(capacity));
		_capacity = capacity;
	}

	public int Capacity => _capacity;

	public int UndoCount => _cursor;

	public int RedoCount => _entries.Count - _cursor;

	public bool CanUndo => _cursor > 0;

	public bool CanRedo => _cursor < _entries.Count;

	public string? UndoTitle => CanUndo ? _entries[_cursor - 1].Title : null;

	public string? RedoTitle => CanRedo ? _entries[_cursor].Title : null;

	// Добавить новое действие. Ветка «вперёд» при этом отбрасывается.
	public void Push(HistoryEntry entry)
	{
		if (_cursor < _entries.Count)
			_entries.RemoveRange(_cursor, _entries.Count - _cursor);

		_entries.Add(entry);

		if (_entries.Count > _capacity)
		{
			var overflow = _entries.Count - _capacity;
			_entries.RemoveRange(0, overflow);
		}

		_cursor = _entries.Count;
	}

	public bool Undo(PixelBuffer buffer)
	{
		if (!CanUndo)
			return false;

		_entries[_cursor - 1].Undo(buffer);
		_cursor--;
		return true;
	}

	public bool Redo(PixelBuffer buffer)
	{
		if (!CanRedo)
			return false;

		_entries[_cursor].Redo(buffer);
		_cursor++;
		return true;
	}

	public void Clear()
	{
		_entries.Clear();
		_cursor = 0;
	}
}
