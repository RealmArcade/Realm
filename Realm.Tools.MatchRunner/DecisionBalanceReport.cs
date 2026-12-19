using System.Buffers;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Realm.Tools.MatchRunner;

/// <summary>
/// Per-decision evidence from two arms of real matches. Every entry is keyed by the stable grouping id (template,
/// ability, building or upgrade), states how often the family was offered and chosen, and reports the marginal effect
/// in winrate points with a confidence interval, a z-score and the spread of the per-seed-block rates. The arms are
/// only ever compared in aggregate: a single-match comparison is not valid evidence and is never produced here.
/// </summary>
public static class DecisionBalanceReport
{
	public const int MinimumMatchesPerArm = MatchRunOptions.MinimumDecisionAbMatches;
	public const int SeedBlocks = 8;
	private const double Z95 = 1.959963985;

	private readonly record struct SeatRecord(int Seat, float DamageDealt, Dictionary<string, int> Opportunities, Dictionary<string, int> Chosen);

	private readonly record struct MatchRecord(int Seed, int WinnerSeat, SeatRecord[] Seats);

	private readonly record struct KeyEffect(
		string Key,
		int OpportunitiesAvailable,
		int OpportunitiesDisabled,
		int ChosenAvailable,
		int ChosenDisabled,
		int HoldersAvailable,
		int HoldersDisabled,
		int DecisiveAvailable,
		int DecisiveDisabled,
		double WinRateAvailable,
		double WinRateDisabled,
		double EffectPoints,
		double IntervalLow,
		double IntervalHigh,
		double ZScore,
		double BlockMin,
		double BlockMax,
		int BlocksMeasured,
		bool InsufficientSamples,
		string Note);

	public static string Write(
		IReadOnlyList<string> firstOrientationLines,
		int firstFamilySeat,
		IReadOnlyList<string> secondOrientationLines,
		int secondFamilySeat,
		MatchRunOptions options,
		IReadOnlyList<string> families,
		string markdownPath,
		double firstSeconds,
		double secondSeconds)
	{
		List<MatchRecord> familyArm = Parse(firstOrientationLines, firstFamilySeat);
		familyArm.AddRange(Parse(secondOrientationLines, secondFamilySeat));
		List<MatchRecord> plainArm = Parse(firstOrientationLines, 3 - firstFamilySeat);
		plainArm.AddRange(Parse(secondOrientationLines, 3 - secondFamilySeat));

		List<KeyEffect> effects = Analyse(familyArm, plainArm, out List<ExcludedKey> excluded);
		double armSeconds = firstSeconds + secondSeconds;
		string markdown = BuildMarkdown(familyArm, plainArm, effects, excluded, options, families, armSeconds, firstSeconds, secondSeconds);
		string json = BuildJson(familyArm, plainArm, effects, excluded, options, families, armSeconds, firstSeconds, secondSeconds);

		string directory = Path.GetDirectoryName(Path.GetFullPath(markdownPath)) ?? Directory.GetCurrentDirectory();
		Directory.CreateDirectory(directory);
		File.WriteAllText(markdownPath, markdown, new UTF8Encoding(false));
		File.WriteAllText(Path.ChangeExtension(markdownPath, ".json"), json, new UTF8Encoding(false));

		return BuildDigest(familyArm, plainArm, effects);
	}

	private static List<MatchRecord> Parse(IReadOnlyList<string> lines, int onlySeat)
	{
		var matches = new List<MatchRecord>(lines.Count);
		foreach (string line in lines)
		{
			if (string.IsNullOrWhiteSpace(line)) continue;

			using JsonDocument document = JsonDocument.Parse(line);
			JsonElement root = document.RootElement;
			if (root.TryGetProperty("error", out _)) continue;
			if (!root.TryGetProperty("perSeat", out JsonElement perSeat) || perSeat.ValueKind != JsonValueKind.Array) continue;

			int seed = root.TryGetProperty("seed", out JsonElement seedValue) ? seedValue.GetInt32() : -1;
			int winnerSeat = root.TryGetProperty("winnerSeat", out JsonElement winnerValue) ? winnerValue.GetInt32() : -1;

			var seats = new List<SeatRecord>(perSeat.GetArrayLength());
			foreach (JsonElement seat in perSeat.EnumerateArray())
			{
				if (!seat.TryGetProperty("seat", out JsonElement seatValue)) continue;
				if (seatValue.GetInt32() != onlySeat) continue;

				var opportunities = new Dictionary<string, int>(StringComparer.Ordinal);
				var chosen = new Dictionary<string, int>(StringComparer.Ordinal);
				if (seat.TryGetProperty("decisions", out JsonElement decisions) && decisions.ValueKind == JsonValueKind.Array)
				{
					foreach (JsonElement decision in decisions.EnumerateArray())
					{
						if (!decision.TryGetProperty("key", out JsonElement keyValue)) continue;
						string key = keyValue.GetString() ?? string.Empty;
						if (key.Length == 0) continue;

						int offered = decision.TryGetProperty("opportunities", out JsonElement offeredValue) ? offeredValue.GetInt32() : 0;
						int selected = decision.TryGetProperty("chosen", out JsonElement chosenValue) ? chosenValue.GetInt32() : 0;
						opportunities[key] = opportunities.TryGetValue(key, out int existingOffers) ? existingOffers + offered : offered;
						chosen[key] = chosen.TryGetValue(key, out int existingChoices) ? existingChoices + selected : selected;
					}
				}

				float damage = seat.TryGetProperty("damageDealt", out JsonElement damageValue) ? damageValue.GetSingle() : 0.0f;
				seats.Add(new SeatRecord(seatValue.GetInt32(), damage, opportunities, chosen));
			}

			matches.Add(new MatchRecord(seed, winnerSeat, seats.ToArray()));
		}

		matches.Sort((left, right) => left.Seed.CompareTo(right.Seed));
		return matches;
	}

	private readonly record struct ExcludedKey(string Key, int OpportunitiesFamily, int OpportunitiesPlain);

	private static List<KeyEffect> Analyse(List<MatchRecord> armA, List<MatchRecord> armB, out List<ExcludedKey> excluded)
	{
		excluded = new List<ExcludedKey>();
		var keys = new SortedSet<string>(StringComparer.Ordinal);
		foreach (MatchRecord match in armA)
		{
			foreach (SeatRecord seat in match.Seats)
			{
				foreach (string key in seat.Opportunities.Keys) keys.Add(key);
			}
		}

		foreach (MatchRecord match in armB)
		{
			foreach (SeatRecord seat in match.Seats)
			{
				foreach (string key in seat.Opportunities.Keys) keys.Add(key);
			}
		}

		var effects = new List<KeyEffect>(keys.Count);
		foreach (string key in keys)
		{
			ArmMeasure available = Measure(armA, key);
			ArmMeasure disabled = Measure(armB, key);
			if (available.Opportunities == 0 || disabled.Opportunities == 0 || available.Holders == 0 || disabled.Holders == 0)
			{
				excluded.Add(new ExcludedKey(key, available.Opportunities, disabled.Opportunities));
				continue;
			}
			(double low, double high, double z) = DifferenceInterval(available, disabled);
			(double blockMin, double blockMax, int blocks) = BlockSpread(armA, armB, key);
			bool insufficient = available.Decisive < MinimumMatchesPerArm || disabled.Decisive < MinimumMatchesPerArm;
			string note = insufficient
				? $"insufficient samples: {available.Decisive} available-arm and {disabled.Decisive} disabled-arm decisive match(es) of {MinimumMatchesPerArm} needed"
				: string.Empty;

			effects.Add(new KeyEffect(
				key,
				available.Opportunities,
				disabled.Opportunities,
				available.Chosen,
				disabled.Chosen,
				available.Holders,
				disabled.Holders,
				available.Decisive,
				disabled.Decisive,
				available.WinRate,
				disabled.WinRate,
				(available.WinRate - disabled.WinRate) * 100.0,
				low * 100.0,
				high * 100.0,
				z,
				blockMin,
				blockMax,
				blocks,
				insufficient,
				note));
		}

		effects.Sort((left, right) => Math.Abs(right.EffectPoints).CompareTo(Math.Abs(left.EffectPoints)));
		return effects;
	}

	private readonly record struct ArmMeasure(int Opportunities, int Chosen, int Holders, int Decisive, double WinRate, int Wins, int Draws);

	private static ArmMeasure Measure(List<MatchRecord> matches, string key)
	{
		int opportunities = 0;
		int chosen = 0;
		int holders = 0;
		int decisive = 0;
		int wins = 0;
		int draws = 0;

		foreach (MatchRecord match in matches)
		{
			foreach (SeatRecord seat in match.Seats)
			{
				if (seat.Opportunities.TryGetValue(key, out int offered)) opportunities += offered;
				int selections = seat.Chosen.TryGetValue(key, out int selected) ? selected : 0;
				chosen += selections;
				if (selections <= 0) continue;

				holders++;
				if (match.WinnerSeat <= 0)
				{
					draws++;
					continue;
				}

				decisive++;
				if (match.WinnerSeat == seat.Seat) wins++;
			}
		}

		double rate = holders > 0 ? (wins + 0.5 * draws) / holders : 0.0;
		return new ArmMeasure(opportunities, chosen, holders, decisive, rate, wins, draws);
	}

	private static (double Low, double High, double Z) DifferenceInterval(in ArmMeasure available, in ArmMeasure disabled)
	{
		if (available.Holders == 0 || disabled.Holders == 0) return (0.0, 0.0, 0.0);

		double difference = available.WinRate - disabled.WinRate;
		double availableVariance = available.WinRate * (1.0 - available.WinRate) / available.Holders;
		double disabledVariance = disabled.WinRate * (1.0 - disabled.WinRate) / disabled.Holders;
		double standardError = Math.Sqrt(availableVariance + disabledVariance);
		if (standardError <= 0.0) return (difference, difference, 0.0);

		return (difference - Z95 * standardError, difference + Z95 * standardError, difference / standardError);
	}

	private static (double Minimum, double Maximum, int Blocks) BlockSpread(List<MatchRecord> armA, List<MatchRecord> armB, string key)
	{
		List<(int Seed, double Effect)> blockEffects = new(SeedBlocks);
		int firstSeed = int.MaxValue;
		int lastSeed = int.MinValue;
		foreach (MatchRecord match in armA)
		{
			if (match.Seed < firstSeed) firstSeed = match.Seed;
			if (match.Seed > lastSeed) lastSeed = match.Seed;
		}

		if (firstSeed == int.MaxValue || lastSeed < firstSeed) return (0.0, 0.0, 0);

		int blockSize = Math.Max(1, (lastSeed - firstSeed + 1) / SeedBlocks);
		for (int block = 0; block < SeedBlocks; block++)
		{
			int blockFirst = firstSeed + block * blockSize;
			int blockLast = block == SeedBlocks - 1 ? lastSeed : blockFirst + blockSize - 1;
			if (blockFirst > lastSeed) break;

			ArmMeasure available = MeasureRange(armA, key, blockFirst, blockLast);
			ArmMeasure disabled = MeasureRange(armB, key, blockFirst, blockLast);
			int seed = blockFirst;
			blockEffects.Add((seed, (available.WinRate - disabled.WinRate) * 100.0));
		}

		double minimum = double.MaxValue;
		double maximum = double.MinValue;
		int measured = 0;
		foreach ((int _, double effect) in blockEffects)
		{
			minimum = Math.Min(minimum, effect);
			maximum = Math.Max(maximum, effect);
			measured++;
		}

		return measured == 0 ? (0.0, 0.0, 0) : (minimum, maximum, measured);
	}

	private static ArmMeasure MeasureRange(List<MatchRecord> matches, string key, int firstSeed, int lastSeed)
	{
		int opportunities = 0;
		int chosen = 0;
		int holders = 0;
		int decisive = 0;
		int wins = 0;
		int draws = 0;

		foreach (MatchRecord match in matches)
		{
			if (match.Seed < firstSeed || match.Seed > lastSeed) continue;

			foreach (SeatRecord seat in match.Seats)
			{
				if (seat.Opportunities.TryGetValue(key, out int offered)) opportunities += offered;
				int selections = seat.Chosen.TryGetValue(key, out int selected) ? selected : 0;
				chosen += selections;
				if (selections <= 0) continue;

				holders++;
				if (match.WinnerSeat <= 0)
				{
					draws++;
					continue;
				}

				decisive++;
				if (match.WinnerSeat == seat.Seat) wins++;
			}
		}

		double rate = holders > 0 ? (wins + 0.5 * draws) / holders : 0.0;
		return new ArmMeasure(opportunities, chosen, holders, decisive, rate, wins, draws);
	}

	private static string BuildMarkdown(
		List<MatchRecord> armA,
		List<MatchRecord> armB,
		List<KeyEffect> effects,
		List<ExcludedKey> excluded,
		MatchRunOptions options,
		IReadOnlyList<string> families,
		double armSeconds,
		double firstOrientationSeconds,
		double secondOrientationSeconds)
	{
		var builder = new StringBuilder();
		int decisiveA = CountDecisive(armA);
		int decisiveB = CountDecisive(armB);

		builder.Append("# Decision balance — ").AppendLine(options.MapPath);
		builder.AppendLine();
		builder.Append("seeds ").Append(options.SeedStart).Append('-').Append(options.SeedStart + options.DecisionAbMatches - 1)
			.Append(" · ").Append(options.Seats).Append(" asientos · política ").Append(options.Policy)
			.Append(" · familias medidas ").Append(string.Join(", ", families)).AppendLine();
		builder.Append("La familia se sienta contra sí misma: la misma partida se juega con el asiento 1 con la familia y el 2 sin ella, y al revés. Cada partida aporta una muestra a cada arma. Orientaciones: ").Append(firstOrientationSeconds.ToString("F1", CultureInfo.InvariantCulture)).Append("s y ").Append(secondOrientationSeconds.ToString("F1", CultureInfo.InvariantCulture)).AppendLine("s.");
		builder.AppendLine();
		builder.AppendLine("**Las armas se comparan en agregado. Comparar una sola partida no es evidencia válida.**");
		builder.AppendLine();
		builder.AppendLine("| arma | muestras (asiento-partida) | decididas | reloj | muestras/s |");
		builder.AppendLine("|---|---|---|---|---|");
		AppendArmRow(builder, "con la familia", armA, decisiveA, armSeconds);
		AppendArmRow(builder, "sin la familia", armB, decisiveB, armSeconds);
		builder.AppendLine();
		builder.Append("Muestra mínima por arma: ").Append(MinimumMatchesPerArm).AppendLine(" muestras decididas (asiento-partida). Por debajo de eso el efecto se declara insuficiente, no se redondea a una conclusión.");
		builder.Append("Claves que solo se ofrecieron en un arma y por eso no se comparan: ").Append(excluded.Count).AppendLine(".");
		ArmTotals withFamily = TotalsOf(armA);
		ArmTotals withoutFamily = TotalsOf(armB);
		(double overallLow, double overallHigh, double overallZ) = OverallInterval(withFamily, withoutFamily);
		builder.Append("Efecto global de la familia: ").Append(FormatPercent(withFamily.WinRate)).Append(" con la familia (").Append(withFamily.Decisive).Append(" decididas) vs ")
			.Append(FormatPercent(withoutFamily.WinRate)).Append(" sin ella (").Append(withoutFamily.Decisive).Append("), ")
			.Append(FormatPoints((withFamily.WinRate - withoutFamily.WinRate) * 100.0)).Append(" pp [").Append(FormatPoints(overallLow * 100.0)).Append('–').Append(FormatPoints(overallHigh * 100.0))
			.Append("] z ").Append(overallZ.ToString("F2", CultureInfo.InvariantCulture)).AppendLine(".");
		builder.AppendLine();
		builder.AppendLine("## Por decisión");
		builder.AppendLine();
		builder.AppendLine("| clave | oport. A/B | elegida A/B | tasa A (n) | tasa B (n) | efecto (pp) | IC95 | z | mín/máx por bloque | veredicto |");
		builder.AppendLine("|---|---|---|---|---|---|---|---|---|---|");

		foreach (KeyEffect effect in effects)
		{
			builder.Append("| ").Append(effect.Key)
				.Append(" | ").Append(effect.OpportunitiesAvailable).Append('/').Append(effect.OpportunitiesDisabled)
				.Append(" | ").Append(effect.ChosenAvailable).Append('/').Append(effect.ChosenDisabled)
				.Append(" | ").Append(FormatPercent(effect.WinRateAvailable)).Append(" (").Append(effect.HoldersAvailable).Append(')')
				.Append(" | ").Append(FormatPercent(effect.WinRateDisabled)).Append(" (").Append(effect.HoldersDisabled).Append(')')
				.Append(" | ").Append(FormatPoints(effect.EffectPoints))
				.Append(" | ").Append(FormatPoints(effect.IntervalLow)).Append("–").Append(FormatPoints(effect.IntervalHigh))
				.Append(" | ").Append(effect.ZScore.ToString("F2", CultureInfo.InvariantCulture))
				.Append(" | ").Append(FormatPoints(effect.BlockMin)).Append(" / ").Append(FormatPoints(effect.BlockMax))
				.Append(" | ").Append(effect.InsufficientSamples ? "muestra insuficiente" : Math.Abs(effect.ZScore) > 2.0 ? "distinto de cero" : "no distinguible")
				.AppendLine(" |");

			if (effect.Note.Length > 0) builder.Append("- ").Append(effect.Key).Append(": ").AppendLine(effect.Note);
		}

		builder.AppendLine();
		builder.AppendLine("El efecto es la tasa de victoria de los asientos con la familia menos la de los asientos sin ella, en puntos porcentuales, en las mismas partidas y en las dos orientaciones. Un intervalo que cruza cero no distingue las dos armas.");
		return builder.ToString();
	}

	private readonly record struct ArmTotals(int Decisive, int Wins, int Draws, double WinRate);

	private static ArmTotals TotalsOf(List<MatchRecord> matches)
	{
		int decisive = 0;
		int wins = 0;
		int draws = 0;
		foreach (MatchRecord match in matches)
		{
			foreach (SeatRecord seat in match.Seats)
			{
				if (match.WinnerSeat <= 0)
				{
					draws++;
					continue;
				}

				decisive++;
				if (match.WinnerSeat == seat.Seat) wins++;
			}
		}

		return new ArmTotals(decisive, wins, draws, decisive > 0 ? (wins + 0.5 * draws) / decisive : 0.0);
	}

	private static (double Low, double High, double Z) OverallInterval(in ArmTotals withFamily, in ArmTotals withoutFamily)
	{
		if (withFamily.Decisive == 0 || withoutFamily.Decisive == 0) return (0.0, 0.0, 0.0);

		double difference = withFamily.WinRate - withoutFamily.WinRate;
		double variance = withFamily.WinRate * (1.0 - withFamily.WinRate) / withFamily.Decisive
			+ withoutFamily.WinRate * (1.0 - withoutFamily.WinRate) / withoutFamily.Decisive;
		double standardError = Math.Sqrt(variance);
		if (standardError <= 0.0) return (difference, difference, 0.0);

		return (difference - Z95 * standardError, difference + Z95 * standardError, difference / standardError);
	}

	private static void AppendArmRow(StringBuilder builder, string label, List<MatchRecord> matches, int decisive, double seconds)
	{
		double perSecond = seconds > 0.0 ? matches.Count / seconds : 0.0;
		builder.Append("| ").Append(label).Append(" | ").Append(matches.Count).Append(" | ").Append(decisive)
			.Append(" | ").Append(seconds.ToString("F1", CultureInfo.InvariantCulture)).Append("s")
			.Append(" | ").Append(perSecond.ToString("F2", CultureInfo.InvariantCulture)).AppendLine(" |");
	}

	private static int CountDecisive(List<MatchRecord> matches)
	{
		int decisive = 0;
		foreach (MatchRecord match in matches) if (match.WinnerSeat > 0) decisive++;
		return decisive;
	}

	private static string BuildJson(
		List<MatchRecord> armA,
		List<MatchRecord> armB,
		List<KeyEffect> effects,
		List<ExcludedKey> excluded,
		MatchRunOptions options,
		IReadOnlyList<string> families,
		double armSeconds,
		double firstOrientationSeconds,
		double secondOrientationSeconds)
	{
		ArrayBufferWriter<byte> buffer = new(4096);
		using (Utf8JsonWriter writer = new(buffer, new JsonWriterOptions { Indented = true }))
		{
			writer.WriteStartObject();
			writer.WriteString("map", options.MapPath);
			writer.WriteNumber("seedFirst", options.SeedStart);
			writer.WriteNumber("seedLast", options.SeedStart + options.DecisionAbMatches - 1);
			writer.WriteNumber("seats", options.Seats);
			writer.WriteString("policy", options.Policy);
			writer.WriteNumber("matchesPerOrientation", options.DecisionAbMatches);
			writer.WriteNumber("minimumMatchesPerArm", MinimumMatchesPerArm);
			writer.WriteNumber("firstOrientationWallClockSeconds", Math.Round(firstOrientationSeconds, 3));
			writer.WriteNumber("secondOrientationWallClockSeconds", Math.Round(secondOrientationSeconds, 3));
			writer.WriteString("design", "the measured family is seated against itself: one seat keeps it and the other loses it, in both orientations");
			writer.WriteString("comparison", "arms are compared in aggregate; a single-match comparison is not valid");

			writer.WriteStartArray("families");
			foreach (string family in families) writer.WriteStringValue(family);
			writer.WriteEndArray();

			writer.WriteStartObject("arms");
			WriteArm(writer, "withFamily", armA, armSeconds);
			WriteArm(writer, "withoutFamily", armB, armSeconds);
			writer.WriteEndObject();

			ArmTotals withFamily = TotalsOf(armA);
			ArmTotals withoutFamily = TotalsOf(armB);
			(double overallLow, double overallHigh, double overallZ) = OverallInterval(withFamily, withoutFamily);
			writer.WriteStartObject("overall");
			WriteTotals(writer, "withFamily", withFamily);
			WriteTotals(writer, "withoutFamily", withoutFamily);
			writer.WriteNumber("differencePoints", Math.Round((withFamily.WinRate - withoutFamily.WinRate) * 100.0, 2));
			writer.WriteNumber("intervalLow", Math.Round(overallLow * 100.0, 2));
			writer.WriteNumber("intervalHigh", Math.Round(overallHigh * 100.0, 2));
			writer.WriteNumber("zScore", Math.Round(overallZ, 3));
			writer.WriteEndObject();

			writer.WriteStartArray("notComparable");
			foreach (ExcludedKey key in excluded)
			{
				writer.WriteStartObject();
				writer.WriteString("key", key.Key);
				writer.WriteNumber("opportunitiesWithFamily", key.OpportunitiesFamily);
				writer.WriteNumber("opportunitiesWithoutFamily", key.OpportunitiesPlain);
				writer.WriteString("reason", "offered in one arm only, so the effect has no denominator in the other");
				writer.WriteEndObject();
			}

			writer.WriteEndArray();

			writer.WriteStartArray("decisions");
			foreach (KeyEffect effect in effects)
			{
				writer.WriteStartObject();
				writer.WriteString("key", effect.Key);
				writer.WriteNumber("opportunitiesAvailable", effect.OpportunitiesAvailable);
				writer.WriteNumber("opportunitiesDisabled", effect.OpportunitiesDisabled);
				writer.WriteNumber("chosenAvailable", effect.ChosenAvailable);
				writer.WriteNumber("chosenDisabled", effect.ChosenDisabled);
				writer.WriteNumber("shareChosenAvailable", Math.Round(Share(effect.ChosenAvailable, effect.OpportunitiesAvailable), 4));
				writer.WriteNumber("shareChosenDisabled", Math.Round(Share(effect.ChosenDisabled, effect.OpportunitiesDisabled), 4));
				writer.WriteNumber("holderMatchesAvailable", effect.HoldersAvailable);
				writer.WriteNumber("holderMatchesDisabled", effect.HoldersDisabled);
				writer.WriteNumber("decisiveAvailable", effect.DecisiveAvailable);
				writer.WriteNumber("decisiveDisabled", effect.DecisiveDisabled);
				writer.WriteNumber("winRateAvailable", Math.Round(effect.WinRateAvailable * 100.0, 2));
				writer.WriteNumber("winRateDisabled", Math.Round(effect.WinRateDisabled * 100.0, 2));
				writer.WriteNumber("effectPoints", Math.Round(effect.EffectPoints, 2));
				writer.WriteNumber("intervalLow", Math.Round(effect.IntervalLow, 2));
				writer.WriteNumber("intervalHigh", Math.Round(effect.IntervalHigh, 2));
				writer.WriteNumber("zScore", Math.Round(effect.ZScore, 3));
				writer.WriteNumber("blockMin", Math.Round(effect.BlockMin, 2));
				writer.WriteNumber("blockMax", Math.Round(effect.BlockMax, 2));
				writer.WriteNumber("blocksMeasured", effect.BlocksMeasured);
				writer.WriteBoolean("insufficientSamples", effect.InsufficientSamples);
				writer.WriteString("note", effect.Note);
				writer.WriteEndObject();
			}

			writer.WriteEndArray();
			writer.WriteEndObject();
		}

		return Encoding.UTF8.GetString(buffer.WrittenSpan);
	}

	private static void WriteTotals(Utf8JsonWriter writer, string name, in ArmTotals totals)
	{
		writer.WriteStartObject(name);
		writer.WriteNumber("decisive", totals.Decisive);
		writer.WriteNumber("wins", totals.Wins);
		writer.WriteNumber("draws", totals.Draws);
		writer.WriteNumber("winRate", Math.Round(totals.WinRate * 100.0, 2));
		writer.WriteEndObject();
	}

	private static void WriteArm(Utf8JsonWriter writer, string name, List<MatchRecord> matches, double seconds)
	{
		writer.WriteStartObject(name);
		writer.WriteNumber("seatSamples", matches.Count);
		writer.WriteNumber("decisive", CountDecisive(matches));
		writer.WriteNumber("wallClockSeconds", Math.Round(seconds, 3));
		writer.WriteNumber("matchesPerSecond", Math.Round(seconds > 0.0 ? matches.Count / seconds : 0.0, 3));
		writer.WriteEndObject();
	}

	private static double Share(int chosen, int opportunities)
	{
		return opportunities > 0 ? (double)chosen / opportunities : 0.0;
	}

	private static string BuildDigest(List<MatchRecord> armA, List<MatchRecord> armB, List<KeyEffect> effects)
	{
		int measured = 0;
		KeyEffect strongest = default;
		double strongestMagnitude = -1.0;
		foreach (KeyEffect effect in effects)
		{
			if (effect.InsufficientSamples) continue;
			measured++;
			double magnitude = Math.Abs(effect.EffectPoints);
			if (magnitude > strongestMagnitude)
			{
				strongestMagnitude = magnitude;
				strongest = effect;
			}
		}

		if (measured == 0)
		{
			return $"decision balance: {armA.Count} vs {armB.Count} muestra(s) asiento-partida, muestra insuficiente en todas las claves (mínimo {MinimumMatchesPerArm} decididas por arma)";
		}

		ArmTotals withFamily = TotalsOf(armA);
		ArmTotals withoutFamily = TotalsOf(armB);
		(double overallLow, double overallHigh, double overallZ) = OverallInterval(withFamily, withoutFamily);
		return $"decision balance: {measured} clave(s) medida(s) sobre {armA.Count} vs {armB.Count} muestras · mayor efecto {strongest.Key} {FormatPoints(strongest.EffectPoints)} pp [{FormatPoints(strongest.IntervalLow)}–{FormatPoints(strongest.IntervalHigh)}] z {strongest.ZScore:F2} · global {FormatPoints((withFamily.WinRate - withoutFamily.WinRate) * 100.0)} pp [{FormatPoints(overallLow * 100.0)}–{FormatPoints(overallHigh * 100.0)}] z {overallZ:F2}";
	}

	private static string FormatPercent(double rate)
	{
		return (rate * 100.0).ToString("F1", CultureInfo.InvariantCulture) + "%";
	}

	private static string FormatPoints(double points)
	{
		return points.ToString("F1", CultureInfo.InvariantCulture);
	}
}
