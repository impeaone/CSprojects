namespace PixelArt.Core;

// Инструменты редактора.
public enum ToolKind
{
	// Карандаш — закрашивает пиксели выбранным цветом.
	Pencil,

	// Ластик — делает пиксели прозрачными.
	Eraser,

	// Линия между точкой нажатия и текущей точкой.
	Line,

	// Прямоугольник (контур).
	Rectangle,

	// Прямоугольник (заливка).
	FilledRectangle,

	// Эллипс (контур).
	Ellipse,

	// Эллипс (заливка).
	FilledEllipse,

	// Заливка замкнутой области.
	Fill,

	// Пипетка — взять цвет с холста.
	Picker,

	// Рука — перемещение по холсту (панорама).
	Hand,

	// Сдвиг рисунка внутри холста (с заворотом).
	Move,
	Grid
}

public static class ToolKindExtensions
{
	// Является ли инструмент рисующим фигуру «от точки до точки».
	public static bool IsShape(this ToolKind tool) => tool is
		ToolKind.Line or ToolKind.Rectangle or ToolKind.FilledRectangle or ToolKind.Ellipse or ToolKind.FilledEllipse or ToolKind.Grid;

	public static ShapeKind ToShapeKind(this ToolKind tool) => tool switch
	{
		ToolKind.Line => ShapeKind.Line,
		ToolKind.Rectangle => ShapeKind.Rectangle,
		ToolKind.FilledRectangle => ShapeKind.FilledRectangle,
		ToolKind.Ellipse => ShapeKind.Ellipse,
		ToolKind.FilledEllipse => ShapeKind.FilledEllipse,
		ToolKind.Grid => ShapeKind.Grid,
		_ => ShapeKind.Line
	};
}
