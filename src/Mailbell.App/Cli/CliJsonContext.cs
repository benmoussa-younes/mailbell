// SPDX-FileCopyrightText: 2026 Younes BENMOUSSA <younes.benmoussa@bit-crafts.com>
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Text.Json.Serialization;

namespace Mailbell.App.Cli;

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(CliSourceDto[]))]
[JsonSerializable(typeof(CliMessageDto[]))]
[JsonSerializable(typeof(CliReadDto))]
[JsonSerializable(typeof(CliMutationDto))]
internal sealed partial class CliJsonContext : JsonSerializerContext
{
}
