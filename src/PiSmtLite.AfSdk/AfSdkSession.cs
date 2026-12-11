using System.Globalization;
using OSIsoft.AF;
using OSIsoft.AF.Asset;
using OSIsoft.AF.Data;
using OSIsoft.AF.PI;
using OSIsoft.AF.Search;
using OSIsoft.AF.Time;
using PiSmtLite.Core.Models;
using PiSmtLite.Core.Services;

namespace PiSmtLite.AfSdk;

/// <summary>
/// IPiSession implementation on top of AVEVA PI AF SDK (NuGet Aveva.AFSDK).
/// All calls are marshalled to the thread pool because AF SDK is synchronous and not thread-affine.
/// </summary>
public sealed class AfSdkSession : IPiSession
{
    private readonly string _serverName;
    private readonly string? _userName;
    private readonly string? _password;
    private readonly string _authMode;
    private PIServer? _server;
    private string[] _attributeNames = Array.Empty<string>();
    private ServerInfo _info = new() { Name = "", ConnectionMode = "AF SDK" };

    public AfSdkSession(string serverName, string? userName = null, string? password = null, string authMode = "Windows")
    {
        _serverName = serverName;
        _userName = userName;
        _password = password;
        _authMode = authMode;
    }

    public bool IsConnected => _server is not null;

    public ServerInfo Info => _info;

    private PIServer Server => _server ?? throw new InvalidOperationException("Нет подключения к PI Data Archive");

    /// <summary>Servers known to this machine (from PI SDK registry / previous connections).</summary>
    public static Task<IReadOnlyList<string>> DiscoverServersAsync(CancellationToken cancellationToken = default)
    {
        return Task.Run<IReadOnlyList<string>>(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                var servers = new PIServers();
                return servers.Cast<PIServer>()
                    .Select(s => s.Name)
                    .Where(n => !string.IsNullOrWhiteSpace(n))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
                    .ToList();
            }
            catch (Exception ex)
            {
                AfSdkErrorLog.Write("PIServers.Discover", ex);
                var hint = ex.ToString().Contains("GetAccessControl", StringComparison.OrdinalIgnoreCase)
                    ? "\n\nПохоже на конфликт AF SDK 3.2.1 с legacy PI SDK: создайте каталог " +
                      "C:\\ProgramData\\OSIsoft\\AF (нужны права администратора) и повторите."
                    : "";
                throw new InvalidOperationException(
                    "Не удалось получить список PI Data Archive. Проверьте, что AF SDK/PI SDK установлен и сервер доступен в сети. " +
                    ex.Message + hint + "\n\nЛог: " + AfSdkErrorLog.FilePath, ex);
            }
        }, cancellationToken);
    }

    public async Task ConnectAsync(CancellationToken cancellationToken = default)
    {
        await Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                var servers = new PIServers();
                var server = servers.Cast<PIServer>().FirstOrDefault(s => string.Equals(s.Name, _serverName, StringComparison.OrdinalIgnoreCase));
                if (server is null)
                {
                    server = servers.Add(_serverName);
                }

                if (!string.IsNullOrWhiteSpace(_userName))
                {
                    var credential = new System.Net.NetworkCredential(_userName, _password);
                    if (string.Equals(_authMode, "PI", StringComparison.OrdinalIgnoreCase))
                    {
                        server.Connect(credential, AFConnectionPreference.PreferPrimary, PIAuthenticationMode.PIUserAuthentication);
                    }
                    else
                    {
                        server.Connect(credential, AFConnectionPreference.PreferPrimary);
                    }
                }
                else
                {
                    // Prefer the collective primary so value writes are accepted; standalone servers ignore this.
                    server.Connect(AFConnectionPreference.PreferPrimary);
                }

                var collective = ReadCollective(server);

                _server = server;
                _attributeNames = server.GetPointAttributeNames().ToArray();
                _info = new ServerInfo
                {
                    Name = server.Name,
                    Version = server.ServerVersion ?? "",
                    Description = server.Description ?? "",
                    ServerTime = SafeServerTime(server),
                    PointCount = SafePointCount(server),
                    ConnectionMode = "AF SDK",
                    CurrentUser = SafeCurrentUser(server),
                    IsCollective = collective.IsCollective,
                    CollectiveMemberName = collective.MemberName,
                    CollectiveRole = collective.Role,
                    CollectiveMemberCount = collective.MemberCount,
                    CollectiveAllowsValueWrites = collective.AllowsValueWrites,
                    CollectiveMembers = collective.Members,
                };
            }
            catch (Exception ex)
            {
                _server = null;
                AfSdkErrorLog.Write("PIServer.Connect", ex);
                var hint = ex.ToString().Contains("GetAccessControl", StringComparison.OrdinalIgnoreCase)
                    ? "\n\nПохоже на конфликт AF SDK 3.2.1 с legacy PI SDK: создайте каталог " +
                      "C:\\ProgramData\\OSIsoft\\AF (нужны права администратора) и повторите."
                    : "";
                throw new InvalidOperationException(
                    $"Не удалось подключиться к «{_serverName}»: {Unwrap(ex)}" + hint + "\n\nЛог: " + AfSdkErrorLog.FilePath, ex);
            }
        }, cancellationToken).ConfigureAwait(false);
    }

    public async Task DisconnectAsync(CancellationToken cancellationToken = default)
    {
        var server = _server;
        _server = null;
        if (server is not null)
        {
            await Task.Run(() =>
            {
                try
                {
                    server.Disconnect();
                }
                catch
                {
                    // Disconnect errors are not actionable for the user.
                }
            }, cancellationToken).ConfigureAwait(false);
        }
    }

    public Task<IReadOnlyList<string>> GetAttributeNamesAsync(CancellationToken cancellationToken = default)
    {
        return Task.FromResult<IReadOnlyList<string>>(_attributeNames);
    }

    public async Task<IReadOnlyList<PiPointSummary>> QueryPointsAsync(PointQuery query, CancellationToken cancellationToken = default)
    {
        return await Task.Run<IReadOnlyList<PiPointSummary>>(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            var server = Server;
            var (mask, searchDescriptor) = GlobMatcher.Normalize(query.Text);
            var hasWildcard = GlobMatcher.ContainsWildcard(mask);
            var effectiveMask = mask.Length == 0 ? "*" : hasWildcard ? mask : $"*{mask}*";

            var attributeNames = new[]
            {
                "Descriptor", "EngUnits", "PointClass", "PointType", "InstrumentTag", "SourceTag",
            };

            var found = new Dictionary<string, PIPoint>(StringComparer.OrdinalIgnoreCase);

            foreach (var point in FindByName(server, effectiveMask, attributeNames, cancellationToken))
            {
                cancellationToken.ThrowIfCancellationRequested();
                found[point.Name] = point;
                if (query.MaxResults > 0 && found.Count >= query.MaxResults)
                {
                    break;
                }
            }

            if (searchDescriptor && mask.Length > 0 && found.Count < query.MaxResults)
            {
                try
                {
                    foreach (var point in FindByDescriptor(server, effectiveMask, attributeNames, cancellationToken))
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        found[point.Name] = point;
                        if (query.MaxResults > 0 && found.Count >= query.MaxResults)
                        {
                            break;
                        }
                    }
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch
                {
                    // Descriptor query syntax is not supported by every PI version; name search is authoritative.
                }
            }

            var results = new List<PiPointSummary>(found.Count);
            foreach (var point in found.Values.OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var summary = ToSummary(point);

                if (!string.IsNullOrWhiteSpace(query.Source) &&
                    !string.Equals(query.Source, summary.Source, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (!string.IsNullOrWhiteSpace(query.PointClass) &&
                    !string.Equals(query.PointClass, summary.PointClass, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (!string.IsNullOrWhiteSpace(query.PointType) &&
                    !string.Equals(query.PointType, summary.PointType, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                results.Add(summary);
            }

            return results;
        }, cancellationToken).ConfigureAwait(false);
    }

    private static IEnumerable<PIPoint> FindByName(PIServer server, string mask, string[] attributes, CancellationToken cancellationToken)
    {
        return PIPoint.FindPIPoints(server, $"name:={mask}", false, attributes, AFSearchTextOption.Contains);
    }

    private static IEnumerable<PIPoint> FindByDescriptor(PIServer server, string mask, string[] attributes, CancellationToken cancellationToken)
    {
        return PIPoint.FindPIPoints(server, $"descriptor:={mask}", false, attributes, AFSearchTextOption.Contains);
    }

    private PiPointSummary ToSummary(PIPoint point)
    {
        return new PiPointSummary
        {
            Name = point.Name,
            Id = point.ID,
            PointType = point.PointType.ToString(),
            PointClass = point.PointClass?.Name ?? "",
            Descriptor = GetAttributeString(point, "Descriptor"),
            EngUnits = GetAttributeString(point, "EngUnits"),
            InstrumentTag = GetAttributeString(point, "InstrumentTag"),
            SourceTag = GetAttributeString(point, "SourceTag"),
        };
    }

    private static string GetAttributeString(PIPoint point, string name)
    {
        try
        {
            return point.GetAttribute(name)?.ToString() ?? "";
        }
        catch
        {
            return "";
        }
    }

    public async Task<PiPointDetails> LoadDetailsAsync(string pointName, CancellationToken cancellationToken = default)
    {
        return await Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            var point = Find(pointName);
            var names = _attributeNames;
            var values = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
            try
            {
                var attributes = point.GetAttributes(names);
                foreach (var pair in attributes)
                {
                    values[pair.Key] = pair.Value;
                }
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException($"Не удалось прочитать атрибуты точки «{pointName}»: {Unwrap(ex)}", ex);
            }

            return new PiPointDetails
            {
                Name = point.Name,
                Id = point.ID,
                PointType = point.PointType.ToString(),
                PointClass = point.PointClass?.Name ?? "",
                Definitions = AttributeCatalog.Describe(names),
                Values = values,
            };
        }, cancellationToken).ConfigureAwait(false);
    }

    public async Task SaveAttributesAsync(string pointName, IReadOnlyDictionary<string, string?> values, CancellationToken cancellationToken = default)
    {
        await Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            var point = Find(pointName);
            var changed = new List<string>();

            foreach (var pair in values)
            {
                var definition = AttributeCatalog.Describe(pair.Key);
                if (!definition.Editable)
                {
                    throw new InvalidOperationException($"Атрибут «{definition.Label}» ({definition.Name}) нельзя изменить");
                }

                if (!AttributeCatalog.TryConvert(definition, pair.Value, out var converted, out var error))
                {
                    throw new InvalidOperationException($"{definition.Label}: {error}");
                }

                var current = point.GetAttribute(definition.Name);
                var typed = CoerceToCurrentType(converted, current);
                point.SetAttribute(definition.Name, typed);
                changed.Add(definition.Name);
            }

            if (changed.Count == 0)
            {
                return;
            }

            var errors = point.SaveAttributes(changed.ToArray());
            if (errors.HasErrors)
            {
                throw new InvalidOperationException("Сервер отклонил изменения: " + FormatErrors(errors));
            }
        }, cancellationToken).ConfigureAwait(false);
    }

    private static object? CoerceToCurrentType(object? value, object? current)
    {
        if (value is null || current is null)
        {
            return value;
        }

        try
        {
            return current switch
            {
                short => Convert.ToInt16(value, CultureInfo.InvariantCulture),
                int => Convert.ToInt32(value, CultureInfo.InvariantCulture),
                long => Convert.ToInt64(value, CultureInfo.InvariantCulture),
                float => Convert.ToSingle(value, CultureInfo.InvariantCulture),
                double => Convert.ToDouble(value, CultureInfo.InvariantCulture),
                bool => Convert.ToBoolean(value, CultureInfo.InvariantCulture),
                string => value.ToString(),
                _ => value,
            };
        }
        catch
        {
            return value;
        }
    }

    public async Task<PiValue> ReadSnapshotAsync(string pointName, CancellationToken cancellationToken = default)
    {
        return await Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            var point = Find(pointName);
            AFValue? value;
            try
            {
                value = point.CurrentValue();
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException($"Не удалось прочитать текущее значение «{pointName}»: {Unwrap(ex)}", ex);
            }

            if (value is null)
            {
                throw new InvalidOperationException($"У точки «{pointName}» нет текущего значения");
            }

            var digits = GetDisplayDigits(point);
            return new PiValue
            {
                Timestamp = value.Timestamp.LocalTime,
                Raw = value.Value,
                Display = FormatValue(value, digits),
                IsGood = value.IsGood,
            };
        }, cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<PiValue>> ReadHistoryAsync(
        string pointName,
        DateTime start,
        DateTime end,
        HistoryMode mode,
        int maxPoints,
        CancellationToken cancellationToken = default)
    {
        return await Task.Run<IReadOnlyList<PiValue>>(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            var point = Find(pointName);
            var range = new AFTimeRange(new AFTime(start), new AFTime(end));
            var digits = GetDisplayDigits(point);
            AFValues? values;

            try
            {
                values = mode == HistoryMode.Plot
                    ? point.PlotValues(range, Math.Clamp(maxPoints, 2, 2000))
                    : point.RecordedValues(range, AFBoundaryType.Inside, "", false, Math.Clamp(maxPoints, 1, 50000));
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException($"Не удалось прочитать историю «{pointName}»: {Unwrap(ex)}", ex);
            }

            if (values is null)
            {
                return Array.Empty<PiValue>();
            }

            var result = new List<PiValue>(values.Count);
            foreach (var value in values)
            {
                cancellationToken.ThrowIfCancellationRequested();
                result.Add(new PiValue
                {
                    Timestamp = value.Timestamp.LocalTime,
                    Raw = value.Value,
                    Display = FormatValue(value, digits),
                    IsGood = value.IsGood,
                });
            }

            return result;
        }, cancellationToken).ConfigureAwait(false);
    }

    public async Task WriteValueAsync(
        string pointName,
        string value,
        DateTime timestamp,
        WriteMode mode,
        CancellationToken cancellationToken = default)
    {
        await Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            var point = Find(pointName);
            var raw = ParseValue(point, value);
            try
            {
                var afValue = new AFValue(raw, new AFTime(timestamp));
                point.UpdateValue(afValue, mode == WriteMode.Insert ? AFUpdateOption.Insert : AFUpdateOption.Replace);
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException($"Не удалось записать значение в «{pointName}»: {Unwrap(ex)}", ex);
            }
        }, cancellationToken).ConfigureAwait(false);
    }

    private static object ParseValue(PIPoint point, string value)
    {
        value = value.Trim();
        try
        {
            return point.PointType switch
            {
                PIPointType.Float32 => float.Parse(value, NumberStyles.Float, CultureInfo.InvariantCulture),
                PIPointType.Float64 => double.Parse(value, NumberStyles.Float, CultureInfo.InvariantCulture),
                PIPointType.Int16 => short.Parse(value, NumberStyles.Integer, CultureInfo.InvariantCulture),
                PIPointType.Int32 => int.Parse(value, NumberStyles.Integer, CultureInfo.InvariantCulture),
                PIPointType.Digital => value,
                PIPointType.Timestamp => DateTime.Parse(value, CultureInfo.CurrentCulture),
                _ => value,
            };
        }
        catch (Exception ex) when (ex is FormatException or OverflowException)
        {
            throw new InvalidOperationException($"«{value}» не соответствует типу точки {point.PointType}", ex);
        }
    }

    public async Task<SecuritySnapshot> LoadSecurityAsync(CancellationToken cancellationToken = default)
    {
        return await Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            var server = Server;
            var identities = new List<PiIdentityInfo>();
            var mappings = new List<PiMappingInfo>();
            var databaseSecurity = new List<PiDatabaseSecurityInfo>();

            try
            {
                foreach (PIIdentity identity in server.Identities)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    identities.Add(ToIdentityInfo(identity));
                }
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException("Не удалось прочитать PI Identities: " + Unwrap(ex), ex);
            }

            try
            {
                foreach (PIIdentityMapping mapping in server.IdentityMappings)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    mappings.Add(new PiMappingInfo
                    {
                        Name = mapping.Name,
                        Principal = mapping.PrincipalName ?? "",
                        Identity = mapping.Identity ?? "",
                        Type = mapping.IdentityMappingType.ToString(),
                        Enabled = mapping.IsEnabled,
                        Description = mapping.Description ?? "",
                    });
                }
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException("Не удалось прочитать PI Mappings: " + Unwrap(ex), ex);
            }

            try
            {
                foreach (PIDatabaseSecurity security in server.DatabaseSecurities)
                {
                    databaseSecurity.Add(new PiDatabaseSecurityInfo
                    {
                        Name = security.Name,
                        SecurityString = security.SecurityString ?? "",
                    });
                }
            }
            catch
            {
                // Some roles cannot read database security; the section is optional.
            }

            return new SecuritySnapshot { Identities = identities, Mappings = mappings, DatabaseSecurity = databaseSecurity };
        }, cancellationToken).ConfigureAwait(false);
    }

    private static PiIdentityInfo ToIdentityInfo(PIIdentity identity)
    {
        var members = new List<string>();
        try
        {
            foreach (var group in identity.GetGroupMemberships())
            {
                members.Add(group);
            }

            foreach (var user in identity.GetUserMemberships())
            {
                members.Add(user);
            }
        }
        catch
        {
            // Some identities cannot enumerate memberships; show the identity anyway.
        }

        return new PiIdentityInfo
        {
            Name = identity.Name,
            Id = identity.ID,
            Type = identity.IdentityType.ToString(),
            Enabled = identity.IsEnabled,
            Description = identity.Description ?? "",
            Members = members,
        };
    }

    public async Task CreateIdentityAsync(string name, string type, CancellationToken cancellationToken = default)
    {
        await Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                var identityType = type switch
                {
                    "PIUser" => PIIdentityType.PIUser,
                    "PIGroup" => PIIdentityType.PIGroup,
                    _ => PIIdentityType.PIIdentity,
                };
                var identity = Server.Identities.Add(name.Trim(), identityType);
                identity.CheckIn();
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException($"Не удалось создать идентичность «{name}»: {Unwrap(ex)}", ex);
            }
        }, cancellationToken).ConfigureAwait(false);
    }

    public async Task DeleteIdentityAsync(string name, CancellationToken cancellationToken = default)
    {
        await Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                if (!Server.Identities.Remove(name))
                {
                    throw new InvalidOperationException("идентичность не найдена");
                }
            }
            catch (Exception ex) when (ex is not InvalidOperationException)
            {
                throw new InvalidOperationException($"Не удалось удалить идентичность «{name}»: {Unwrap(ex)}", ex);
            }
        }, cancellationToken).ConfigureAwait(false);
    }

    public async Task SetIdentityEnabledAsync(string name, bool enabled, CancellationToken cancellationToken = default)
    {
        await Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                var identity = Server.Identities[name] ?? throw new InvalidOperationException("идентичность не найдена");
                identity.IsEnabled = enabled;
                identity.CheckIn();
            }
            catch (Exception ex) when (ex is not InvalidOperationException)
            {
                throw new InvalidOperationException($"Не удалось изменить идентичность «{name}»: {Unwrap(ex)}", ex);
            }
        }, cancellationToken).ConfigureAwait(false);
    }

    public async Task AddIdentityMemberAsync(string identityName, string memberName, CancellationToken cancellationToken = default)
    {
        await Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                var identity = Server.Identities[identityName] ?? throw new InvalidOperationException($"Идентичность «{identityName}» не найдена");
                _ = Server.Identities[memberName] ?? throw new InvalidOperationException($"Идентичность «{memberName}» не найдена");
                var members = identity.GetGroupMemberships().ToList();
                if (members.Any(m => string.Equals(m, memberName, StringComparison.OrdinalIgnoreCase)))
                {
                    throw new InvalidOperationException($"«{memberName}» уже входит в «{identityName}»");
                }

                members.Add(memberName);
                identity.SetGroupMemberships(members);
                identity.CheckIn();
            }
            catch (Exception ex) when (ex is not InvalidOperationException)
            {
                throw new InvalidOperationException($"Не удалось добавить «{memberName}»: {Unwrap(ex)}", ex);
            }
        }, cancellationToken).ConfigureAwait(false);
    }

    public async Task RemoveIdentityMemberAsync(string identityName, string memberName, CancellationToken cancellationToken = default)
    {
        await Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                var identity = Server.Identities[identityName] ?? throw new InvalidOperationException($"Идентичность «{identityName}» не найдена");
                var members = identity.GetGroupMemberships()
                    .Where(m => !string.Equals(m, memberName, StringComparison.OrdinalIgnoreCase))
                    .ToList();
                identity.SetGroupMemberships(members);
                identity.CheckIn();
            }
            catch (Exception ex) when (ex is not InvalidOperationException)
            {
                throw new InvalidOperationException($"Не удалось убрать «{memberName}»: {Unwrap(ex)}", ex);
            }
        }, cancellationToken).ConfigureAwait(false);
    }

    public async Task CreateMappingAsync(string name, string principal, string identity, string type, CancellationToken cancellationToken = default)
    {
        await Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                var mappingType = type switch
                {
                    "Role" => PIIdentityMappingType.Role,
                    "ClientCredential" => PIIdentityMappingType.ClientCredential,
                    "OIDC" => PIIdentityMappingType.OIDC,
                    _ => PIIdentityMappingType.Windows,
                };
                var mapping = Server.IdentityMappings.Add(name.Trim(), principal.Trim(), identity.Trim(), mappingType);
                mapping.CheckIn();
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException($"Не удалось создать mapping «{name}»: {Unwrap(ex)}", ex);
            }
        }, cancellationToken).ConfigureAwait(false);
    }

    public async Task DeleteMappingAsync(string name, CancellationToken cancellationToken = default)
    {
        await Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                if (!Server.IdentityMappings.Remove(name))
                {
                    throw new InvalidOperationException("mapping не найден");
                }
            }
            catch (Exception ex) when (ex is not InvalidOperationException)
            {
                throw new InvalidOperationException($"Не удалось удалить mapping «{name}»: {Unwrap(ex)}", ex);
            }
        }, cancellationToken).ConfigureAwait(false);
    }

    public async Task SetMappingEnabledAsync(string name, bool enabled, CancellationToken cancellationToken = default)
    {
        await Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                var mapping = Server.IdentityMappings[name] ?? throw new InvalidOperationException("mapping не найден");
                mapping.IsEnabled = enabled;
                mapping.CheckIn();
            }
            catch (Exception ex) when (ex is not InvalidOperationException)
            {
                throw new InvalidOperationException($"Не удалось изменить mapping «{name}»: {Unwrap(ex)}", ex);
            }
        }, cancellationToken).ConfigureAwait(false);
    }

    public async Task<BulkEditResult> BulkEditAsync(
        IReadOnlyList<string> pointNames,
        IReadOnlyDictionary<string, string?> changes,
        IProgress<BulkProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var started = DateTime.UtcNow;
        var errors = new List<string>();
        var succeeded = 0;
        var total = pointNames.Count;

        for (var i = 0; i < total; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var name = pointNames[i];
            progress?.Report(new BulkProgress { Done = i, Total = total, CurrentPoint = name });
            try
            {
                await SaveAttributesAsync(name, changes, cancellationToken).ConfigureAwait(false);
                succeeded++;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                errors.Add($"{name}: {ex.Message}");
            }
        }

        progress?.Report(new BulkProgress { Done = total, Total = total, CurrentPoint = "" });
        return new BulkEditResult
        {
            Total = total,
            Succeeded = succeeded,
            Failed = total - succeeded,
            Errors = errors,
            Duration = DateTime.UtcNow - started,
        };
    }

    public async Task<BulkCreateResult> BulkCreateAsync(
        BulkCreateRequest request,
        IProgress<BulkProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var created = new List<string>();
        var failed = new List<string>();
        var errors = new List<string>();
        IReadOnlyDictionary<string, object?> templateAttributes = new Dictionary<string, object?>();

        if (!string.IsNullOrWhiteSpace(request.SourceTemplate))
        {
            try
            {
                var template = await LoadDetailsAsync(request.SourceTemplate, cancellationToken).ConfigureAwait(false);
                templateAttributes = template.Values;
            }
            catch (Exception ex)
            {
                errors.Add($"Шаблон «{request.SourceTemplate}» не прочитан: {ex.Message}");
            }
        }

        for (var i = 0; i < request.Names.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var name = request.Names[i].Trim();
            progress?.Report(new BulkProgress { Done = i, Total = request.Names.Count, CurrentPoint = name });

            if (name.Length == 0 || name.Contains(' '))
            {
                failed.Add(name);
                errors.Add($"«{name}»: имя не может быть пустым или содержать пробелы");
                continue;
            }

            try
            {
                var attributes = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
                foreach (var pair in templateAttributes)
                {
                    attributes[pair.Key] = pair.Value;
                }

                attributes["PointType"] = request.Attributes.TryGetValue("PointType", out var pointType) && !string.IsNullOrWhiteSpace(pointType)
                    ? pointType
                    : attributes.TryGetValue("PointType", out var inherited) ? inherited : "Float32";

                foreach (var pair in request.Attributes)
                {
                    var definition = AttributeCatalog.Describe(pair.Key);
                    if (!AttributeCatalog.TryConvert(definition, pair.Value, out var converted, out var error))
                    {
                        throw new InvalidOperationException($"{definition.Label}: {error}");
                    }

                    attributes[definition.Name] = converted;
                }

                var idictionary = attributes
                    .Where(pair => pair.Value is not null)
                    .ToDictionary(pair => pair.Key, pair => pair.Value!);

                await Task.Run(() =>
                {
                    Server.CreatePIPoint(name, idictionary);
                }, cancellationToken).ConfigureAwait(false);
                created.Add(name);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                failed.Add(name);
                errors.Add($"{name}: {Unwrap(ex)}");
            }
        }

        progress?.Report(new BulkProgress { Done = request.Names.Count, Total = request.Names.Count });
        return new BulkCreateResult { Created = created, Failed = failed, Errors = errors };
    }

    private PIPoint Find(string pointName)
    {
        var point = PIPoint.FindPIPoint(Server, pointName);
        return point ?? throw new InvalidOperationException($"Точка «{pointName}» не найдена");
    }

    private static int GetDisplayDigits(PIPoint point)
    {
        try
        {
            return Convert.ToInt32(point.GetAttribute("DisplayDigits"), CultureInfo.InvariantCulture);
        }
        catch
        {
            return 2;
        }
    }

    private static string FormatValue(AFValue value, int digits)
    {
        return value.Value switch
        {
            null => "",
            string text => text,
            bool flag => flag ? "Да" : "Нет",
            double or float or decimal => value.DisplayValue(digits, CultureInfo.InvariantCulture, false),
            IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
            _ => value.Value.ToString() ?? "",
        };
    }

    private static string FormatErrors(AFErrors<string> errors)
    {
        return string.Join("; ", errors.Errors.Select(pair => $"{pair.Key}: {pair.Value.Message}"));
    }

    private static string Unwrap(Exception ex)
    {
        var current = ex;
        while (current.InnerException is not null && current.Message.StartsWith("Не удалось", StringComparison.Ordinal) == false)
        {
            current = current.InnerException;
        }

        return current.Message;
    }

    private readonly record struct CollectiveState(
        bool IsCollective,
        string? MemberName,
        string? Role,
        int MemberCount,
        bool AllowsValueWrites,
        IReadOnlyList<string> Members);

    /// <summary>
    /// Reads PI Collective metadata after connecting. Standalone servers report IsCollective=false.
    /// Every call is optional: collective info must never block using the server.
    /// </summary>
    private static CollectiveState ReadCollective(PIServer server)
    {
        try
        {
            var collective = server.Collective;
            if (collective is null)
            {
                return new CollectiveState(false, null, null, 0, true, Array.Empty<string>());
            }

            var allowsWrites = true;
            try
            {
                allowsWrites = collective.AllowWriteValues;
            }
            catch
            {
                // Older PI versions may not expose this flag; assume writes are allowed.
            }

            PICollectiveMember? current = null;
            try
            {
                current = collective.CurrentMember;
            }
            catch
            {
                // Current member is best-effort metadata.
            }

            var members = new List<string>();
            try
            {
                foreach (PICollectiveMember member in collective.Members)
                {
                    members.Add($"{member.Name} ({member.ServerRole})");
                }
            }
            catch
            {
                // Member list is best-effort metadata.
            }

            return new CollectiveState(
                true,
                current?.Name,
                current?.ServerRole.ToString(),
                members.Count,
                allowsWrites,
                members);
        }
        catch
        {
            return new CollectiveState(false, null, null, 0, true, Array.Empty<string>());
        }
    }

    private static DateTime? SafeServerTime(PIServer server)
    {
        try
        {
            return server.ServerTime.LocalTime;
        }
        catch
        {
            return null;
        }
    }

    private static long? SafePointCount(PIServer server)
    {
        try
        {
            return server.GetPointCount();
        }
        catch
        {
            return null;
        }
    }

    private static string? SafeCurrentUser(PIServer server)
    {
        try
        {
            return server.CurrentUserName;
        }
        catch
        {
            return null;
        }
    }

    public ValueTask DisposeAsync()
    {
        var server = _server;
        _server = null;
        return server is null ? ValueTask.CompletedTask : new ValueTask(DisconnectAsync());
    }
}
