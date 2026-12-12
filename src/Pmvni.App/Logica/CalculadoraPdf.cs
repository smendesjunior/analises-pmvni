using System.Globalization;

namespace Pmvni.App;

/// <summary>Contas locais da prancha. Nenhum limite normativo é presumido.</summary>
internal static partial class CalculadoraPdf
{
    static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    internal static string[] Campos(string nome) => nome switch
    {
        "Rampa" => ["Desnível (m)", "Projeção horizontal (m)"],
        "Escada" => ["Profundidade do piso (cm)", "Altura do espelho (cm)"],
        "Ocupação" => ["Área de projeção (m²)", "Área do terreno (m²)"],
        "Aproveitamento" => ["Área computável (m²)", "Área do terreno (m²)"],
        "Permeabilidade" => ["Área permeável (m²)", "Área do terreno (m²)"],
        "Iluminação" => ["Área de iluminação (m²)", "Área do piso (m²)"],
        "Ventilação" => ["Área efetiva de ventilação (m²)", "Área do piso (m²)"],
        "Escala" => ["Distância no papel (cm)", "Denominador da escala (1:n)"],
        "Unidades" => ["Comprimento (m)"],
        "Áreas" => ["Largura do retângulo (m)", "Comprimento do retângulo (m)"],
        "Desnível" => ["Nível inicial (m)", "Nível final (m)"],
        "Vagas" => ["Área considerada (m²)", "Área por vaga (m²/vaga)"],
        _ => throw new ArgumentException("Selecione uma operação da calculadora.")
    };

    static string? ErroDeSinal(string nome, int indice, decimal valor)
    {
        if (nome == "Desnível") return null;
        if (indice == 1 || nome is "Escada" or "Áreas" or "Escala")
            return valor <= 0 ? "deve ser maior que zero." : null;
        return valor < 0 ? "não pode ser negativo." : null;
    }

    internal static string Calcular(string nome, double[] valores)
    {
        var campos = Campos(nome);
        if (valores.Length != campos.Length)
            throw new ArgumentException("Informe todos os valores de " + nome + ".");

        // Usar decimal evita acrescentar uma vaga ao arredondar uma divisão exata.
        decimal Ler(int i)
        {
            if (!double.IsFinite(valores[i]))
                throw new ArgumentException($"Informe um número válido para {campos[i]}.");
            decimal valor = (decimal)valores[i];
            if (valor == 0 && valores[i] != 0) throw new OverflowException();
            if (ErroDeSinal(nome, i, valor) is { } erro)
                throw new ArgumentException($"{campos[i]} {erro}");
            return valor;
        }

        static string N(decimal valor) => valor.ToString(
            valor != 0 && Math.Abs(valor) < .0001m ? "0.00##########################" : "#,##0.00##", PtBr);

        try
        {
            decimal a = Ler(0);
            if (nome == "Unidades") return $"{N(a)} m = {N(a * 100)} cm = {N(a * 1000)} mm";
            decimal b = Ler(1);
            string Percentual(string rotulo) => $"{rotulo} = {N(a)} ÷ {N(b)} × 100 = {N(a / b * 100)}%";
            return nome switch
            {
                "Rampa" => $"Ângulo = arctan({N(a)} ÷ {N(b)}) = {N((decimal)(Math.Atan2((double)a, (double)b) * 180 / Math.PI))}°. " +
                    Percentual("Inclinação"),
                "Escada" => $"Piso + 2 × espelho = {N(a)} + 2 × {N(b)} = {N(a + 2 * b)} cm",
                "Ocupação" => Percentual("Taxa de ocupação"),
                "Aproveitamento" => $"Coeficiente de aproveitamento = {N(a)} ÷ {N(b)} = {N(a / b)}",
                "Permeabilidade" => Percentual("Taxa de permeabilidade"),
                "Iluminação" => Percentual("Iluminação em relação ao piso"),
                "Ventilação" => Percentual("Ventilação efetiva em relação ao piso"),
                "Escala" => $"Distância real = {N(a)} cm × {N(b)} ÷ 100 = {N(a * b / 100)} m",
                "Áreas" => $"Área do retângulo = {N(a)} m × {N(b)} m = {N(a * b)} m²",
                "Desnível" => $"Desnível = {N(b)} m − ({N(a)} m) = {N(b - a)} m",
                "Vagas" => $"Vagas = {N(a)} ÷ {N(b)} = {N(a / b)}. Arredondando para cima, {decimal.Ceiling(a / b).ToString("N0", PtBr)}.",
                _ => throw new ArgumentException("Selecione uma operação da calculadora.")
            };
        }
        catch (OverflowException)
        {
            throw new ArgumentException("Valor fora da faixa da calculadora. Confira os números e as unidades.");
        }
    }
}
