namespace PixelArt.Core;

// Преобразование координат «экран ↔ холст» и состояние навигации (зум + сдвиг).
// Масштаб измеряется в DIP на один пиксель рисунка: Zoom = 8 значит
// один пиксель рисунка занимает 8x8 DIP на экране.
public sealed class ViewPort
{
	public const double MinZoom = 0.25;
	public const double MaxZoom = 64;
	public const double DefaultZoom = 8;

	// Масштаб: сколько экранных DIP приходится на 1 пиксель рисунка.
	public double Zoom { get; private set; } = DefaultZoom;

	// Положение левого верхнего угла холста на экране (в DIP).
	public double OffsetX { get; private set; }

	public double OffsetY { get; private set; }

	public bool IsFitToWindow { get; private set; } = true;

	// Точка экрана → координаты холста (может быть дробной и за пределами холста).
	public PointD ScreenToArt(double screenX, double screenY)
		=> new((screenX - OffsetX) / Zoom, (screenY - OffsetY) / Zoom);

	// Точка экрана → целочисленный пиксель холста.
	public PixelPoint ScreenToPixel(double screenX, double screenY)
	{
		var art = ScreenToArt(screenX, screenY);
		return new PixelPoint((int)Math.Floor(art.X), (int)Math.Floor(art.Y));
	}

	// Координаты холста → точка экрана.
	public PointD ArtToScreen(double artX, double artY)
		=> new(OffsetX + artX * Zoom, OffsetY + artY * Zoom);

	// Масштаб, при котором холст целиком помещается в окно.
	public double GetFitZoom(int artWidth, int artHeight, double viewWidth, double viewHeight, double padding = 8)
	{
		if (viewWidth <= 0 || viewHeight <= 0 || artWidth <= 0 || artHeight <= 0)
			return DefaultZoom;

		var availableWidth = Math.Max(1, viewWidth - padding * 2);
		var availableHeight = Math.Max(1, viewHeight - padding * 2);
		var zoom = Math.Min(availableWidth / artWidth, availableHeight / artHeight);
		return Math.Clamp(zoom, MinZoom, MaxZoom);
	}

	// Вписать холст в окно и отцентрировать.
	public void Fit(int artWidth, int artHeight, double viewWidth, double viewHeight, double padding = 8)
	{
		Zoom = GetFitZoom(artWidth, artHeight, viewWidth, viewHeight, padding);
		Center(artWidth, artHeight, viewWidth, viewHeight);
		IsFitToWindow = true;
	}

	// Отцентрировать холст при текущем масштабе.
	public void Center(int artWidth, int artHeight, double viewWidth, double viewHeight)
	{
		OffsetX = Math.Round((viewWidth - artWidth * Zoom) / 2);
		OffsetY = Math.Round((viewHeight - artHeight * Zoom) / 2);
	}

	// Установить масштаб с сохранением точки под курсором.
	public void SetZoom(double zoom, double anchorX, double anchorY)
	{
		var clamped = Math.Clamp(zoom, MinZoom, MaxZoom);
		if (Math.Abs(clamped - Zoom) < 0.0001)
			return;

		var factor = clamped / Zoom;
		OffsetX = anchorX - (anchorX - OffsetX) * factor;
		OffsetY = anchorY - (anchorY - OffsetY) * factor;
		Zoom = clamped;
		IsFitToWindow = false;
	}

	// Изменить масштаб в заданное число раз относительно экранной точки.
	public void ZoomAt(double factor, double anchorX, double anchorY) => SetZoom(Zoom * factor, anchorX, anchorY);

	// Изменить масштаб относительно центра окна.
	public void ZoomAtCenter(double factor, double viewWidth, double viewHeight)
		=> ZoomAt(factor, viewWidth / 2, viewHeight / 2);

	public void Pan(double dx, double dy)
	{
		if (dx == 0 && dy == 0)
			return;

		OffsetX += dx;
		OffsetY += dy;
		IsFitToWindow = false;
	}

	// Не дать холсту «уехать» за пределы окна: хотя бы часть рисунка должна оставаться видимой.
	public void ClampToView(int artWidth, int artHeight, double viewWidth, double viewHeight)
	{
		var canvasWidth = artWidth * Zoom;
		var canvasHeight = artHeight * Zoom;
		var margin = Math.Min(48, Math.Min(viewWidth, viewHeight) / 3);

		var minX = margin - canvasWidth;
		var maxX = viewWidth - margin;
		var minY = margin - canvasHeight;
		var maxY = viewHeight - margin;

		OffsetX = Math.Clamp(OffsetX, Math.Min(minX, maxX), Math.Max(minX, maxX));
		OffsetY = Math.Clamp(OffsetY, Math.Min(minY, maxY), Math.Max(minY, maxY));
	}

	// Сбросить масштаб на 1:1 и отцентрировать.
	public void ResetToOneToOne(int artWidth, int artHeight, double viewWidth, double viewHeight)
	{
		Zoom = DefaultZoom;
		Center(artWidth, artHeight, viewWidth, viewHeight);
		IsFitToWindow = false;
	}

	// Видимая часть холста в пикселях рисунка (для оптимизации отрисовки).
	public (int Left, int Top, int Right, int Bottom) GetVisiblePixelRange(
		int artWidth, int artHeight, double viewWidth, double viewHeight)
	{
		var left = (int)Math.Floor((0 - OffsetX) / Zoom);
		var top = (int)Math.Floor((0 - OffsetY) / Zoom);
		var right = (int)Math.Ceiling((viewWidth - OffsetX) / Zoom);
		var bottom = (int)Math.Ceiling((viewHeight - OffsetY) / Zoom);

		left = Math.Clamp(left, 0, artWidth);
		top = Math.Clamp(top, 0, artHeight);
		right = Math.Clamp(right, 0, artWidth);
		bottom = Math.Clamp(bottom, 0, artHeight);

		return (left, top, right, bottom);
	}
}
