// Copyright (c) Bili Copilot. All rights reserved.

using BiliCopilot.UI.Models;
using BiliCopilot.UI.ViewModels.Core;
using BiliCopilot.Visor.Models;
using Richasy.AgentKernel;
using Richasy.BiliKernel.Models.Media;
using System.Text.Json.Serialization;

namespace BiliCopilot.UI;

[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(PersistedTabsSession))]
[JsonSerializable(typeof(SessionTab))]
[JsonSerializable(typeof(List<SessionTab>))]
[JsonSerializable(typeof(TabMedia))]
[JsonSerializable(typeof(TabKind))]
[JsonSerializable(typeof(MediaIdentifier))]
[JsonSerializable(typeof(List<string>))]
[JsonSerializable(typeof(ChatClientConfiguration))]
[JsonSerializable(typeof(PinItem))]
[JsonSerializable(typeof(List<PinItem>))]
[JsonSerializable(typeof(VisorCommand))]
[JsonSerializable(typeof(VisorResponse))]
internal sealed partial class GlobalSerializeContext : JsonSerializerContext
{
}
