using Pmvni.App;

if (args is ["--ocr"])
{
    Console.InputEncoding = System.Text.Encoding.UTF8;
    Console.OutputEncoding = new System.Text.UTF8Encoding(false);
    var motor = Windows.Media.Ocr.OcrEngine.TryCreateFromLanguage(new Windows.Globalization.Language("pt-BR"))
        ?? Windows.Media.Ocr.OcrEngine.TryCreateFromUserProfileLanguages();
    if (motor is null) return 2;
    while (Console.ReadLine() is { } png)
    {
        try
        {
            var arquivo = await Windows.Storage.StorageFile.GetFileFromPathAsync(png);
            using var fluxo = await arquivo.OpenReadAsync();
            var decoder = await Windows.Graphics.Imaging.BitmapDecoder.CreateAsync(fluxo);
            using var bitmap = await decoder.GetSoftwareBitmapAsync(Windows.Graphics.Imaging.BitmapPixelFormat.Bgra8, Windows.Graphics.Imaging.BitmapAlphaMode.Ignore);
            var leitura = await motor.RecognizeAsync(bitmap);
            Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(leitura.Lines.SelectMany(l => l.Words).Select(w =>
                new { texto = w.Text, x = w.BoundingRect.X, y = w.BoundingRect.Y, largura = w.BoundingRect.Width, altura = w.BoundingRect.Height })));
        }
        catch (Exception e) { Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(new { erro = e.GetType().Name })); }
    }
    return 0;
}

if (args.Length != 1 || !Directory.Exists(args[0]))
{
    Console.Error.WriteLine("Informe a pasta do acervo PDF do Alfresco.");
    return 2;
}
var pasta = Path.GetFullPath(args[0]);
var arquivos = Directory.GetFiles(pasta, "*.pdf", SearchOption.AllDirectories);
int feitos = 0, falhas = 0, ocr = 0;
await Parallel.ForEachAsync(arquivos, new ParallelOptions { MaxDegreeOfParallelism = 4 }, async (arquivo, _) =>
{
    var relativo = Path.GetRelativePath(pasta, arquivo);
    try
    {
        var entrada = await TextoPdfAlvara.LerAsync(arquivo, relativo);
        Interlocked.Add(ref ocr, entrada.PaginasOcr);
        if (entrada.Incompleto) Interlocked.Increment(ref falhas);
    }
    catch (Exception e) when (e is not OutOfMemoryException)
    {
        Interlocked.Increment(ref falhas);
        Console.Error.WriteLine($"{relativo}: {e.GetType().Name}");
    }
    var atual = Interlocked.Increment(ref feitos);
    if (atual % 100 == 0 || atual == arquivos.Length)
        Console.WriteLine($"{atual}/{arquivos.Length} PDFs; {ocr} páginas OCR; {falhas} pendências.");
});
return falhas == 0 ? 0 : 1;
