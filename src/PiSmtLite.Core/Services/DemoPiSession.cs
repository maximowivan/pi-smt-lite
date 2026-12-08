using System.Globalization;
using PiSmtLite.Core.Models;

namespace PiSmtLite.Core.Services;

/// <summary>Fully offline PI Data Archive emulator with deterministic synthetic history.</summary>
public sealed class DemoPiSession : IPiSession
{
    private readonly object _sync = new();
    private readonly Dictionary<string, DemoPoint> _byName;
    private readonly List<DemoPoint> _points;
    private readonly List<PiIdentityInfo> _identities;
    private readonly List<PiMappingInfo> _mappings;
    private ServerInfo _info = new() { Name = "DEMO-PI-01", ConnectionMode = "Demo" };
    private int _nextId;

    public DemoPiSession()
    {
        var dataset = DemoDataFactory.Create();
        _points = dataset.Points.ToList();
        _byName = _points.ToDictionary(p => p.Name, StringComparer.OrdinalIgnoreCase);
        _nextId = _points.Count + 1;

        _identities = BuildIdentities();
        _mappings = BuildMappings();
    }

    public bool IsConnected { get; private set; }

    public ServerInfo Info
    {
        get
        {
            lock (_sync)
            {
                return _info;
            }
        }
    }

    public Task ConnectAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        IsConnected = true;
        lock (_sync)
        {
            _info = new ServerInfo
            {
                Name = "DEMO-PI-01",
                Version = "PI Data Archive 2023 R2 (демо)",
                Description = "Локальный демонстрационный сервер. Данные синтетические, сервер PI не требуется.",
                ServerTime = DateTime.Now,
                PointCount = _points.Count,
                ConnectionMode = "Demo",
                CurrentUser = "demo\\operator",
            };
        }

        return Task.CompletedTask;
    }

    public Task DisconnectAsync(CancellationToken cancellationToken = default)
    {
        IsConnected = false;
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<string>> GetAttributeNamesAsync(CancellationToken cancellationToken = default)
    {
        return Task.FromResult<IReadOnlyList<string>>(DemoDataFactory.AttributeNames);
    }

    public async Task<IReadOnlyList<PiPointSummary>> QueryPointsAsync(PointQuery query, CancellationToken cancellationToken = default)
    {
        await Task.Delay(90, cancellationToken).ConfigureAwait(false);
        List<DemoPoint> snapshot;
        lock (_sync)
        {
            snapshot = _points.ToList();
        }

        var (mask, searchDescriptor) = GlobMatcher.Normalize(query.Text);
        var hasWildcard = GlobMatcher.ContainsWildcard(mask);
        var results = new List<PiPointSummary>();

        foreach (var point in snapshot)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (mask.Length > 0)
            {
                var textMatch = hasWildcard
                    ? GlobMatcher.IsMatch(point.Name, mask) ||
                      (searchDescriptor && GlobMatcher.IsMatch(point.Attributes.TryGetValue("Descriptor", out var d) ? d?.ToString() ?? "" : "", mask))
                    : point.Name.Contains(mask, StringComparison.OrdinalIgnoreCase) ||
                      (searchDescriptor && (point.Attributes.TryGetValue("Descriptor", out var d2) ? d2?.ToString() ?? "" : "").Contains(mask, StringComparison.OrdinalIgnoreCase));

                if (!textMatch)
                {
                    continue;
                }
            }

            var source = point.Name.Contains(':') ? point.Name[..point.Name.IndexOf(':')] : "";
            if (!string.IsNullOrWhiteSpace(query.Source) && !string.Equals(query.Source, source, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (!string.IsNullOrWhiteSpace(query.PointClass) && !string.Equals(query.PointClass, point.PointClass, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (!string.IsNullOrWhiteSpace(query.PointType) && !string.Equals(query.PointType, point.PointType, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            results.Add(ToSummary(point));
            if (query.MaxResults > 0 && results.Count >= query.MaxResults)
            {
                break;
            }
        }

        return results.OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public async Task<PiPointDetails> LoadDetailsAsync(string pointName, CancellationToken cancellationToken = default)
    {
        await Task.Delay(20, cancellationToken).ConfigureAwait(false);
        DemoPoint point;
        lock (_sync)
        {
            point = Find(pointName);
        }

        var definitions = AttributeCatalog.Describe(DemoDataFactory.AttributeNames);
        var values = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in DemoDataFactory.AttributeNames)
        {
            values[name] = point.Attributes.TryGetValue(name, out var value) ? value : null;
        }

        return new PiPointDetails
        {
            Name = point.Name,
            Id = point.Id,
            PointType = point.PointType,
            PointClass = point.PointClass,
            Definitions = definitions,
            Values = values,
        };
    }

    public async Task SaveAttributesAsync(string pointName, IReadOnlyDictionary<string, string?> values, CancellationToken cancellationToken = default)
    {
        await Task.Delay(40, cancellationToken).ConfigureAwait(false);
        lock (_sync)
        {
            var point = Find(pointName);
            var canonical = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
            foreach (var pair in values)
            {
                var definition = AttributeCatalog.Describe(pair.Key);
                if (!point.Attributes.ContainsKey(pair.Key) && !point.Attributes.ContainsKey(definition.Name))
                {
                    throw new InvalidOperationException($"Атрибут «{pair.Key}» отсутствует у точки {point.Name}");
                }

                if (!definition.Editable)
                {
                    throw new InvalidOperationException($"Атрибут «{definition.Label}» ({definition.Name}) нельзя изменить");
                }

                if (!AttributeCatalog.TryConvert(definition, pair.Value, out var converted, out var error))
                {
                    throw new InvalidOperationException($"{definition.Label}: {error}");
                }

                Validate(point, definition, converted);
                canonical[definition.Name] = converted;
            }

            foreach (var pair in canonical)
            {
                var key = point.Attributes.Keys.FirstOrDefault(k => string.Equals(k, pair.Key, StringComparison.OrdinalIgnoreCase)) ?? pair.Key;
                point.Attributes[key] = pair.Value;
            }

            point.Attributes["ChangeDate"] = DateTime.Now.ToString("dd.MM.yyyy HH:mm:ss", CultureInfo.InvariantCulture);
            point.Attributes["Changer"] = "demo\\operator";
        }
    }

    private static void Validate(DemoPoint point, AttributeDefinition definition, object? value)
    {
        switch (definition.Name.ToLowerInvariant())
        {
            case "span":
                if (Convert.ToDouble(value, CultureInfo.InvariantCulture) < 0)
                {
                    throw new InvalidOperationException("Span не может быть отрицательным");
                }

                break;
            case "displaydigits":
                var digits = Convert.ToInt32(value, CultureInfo.InvariantCulture);
                if (digits is < -5 or > 10)
                {
                    throw new InvalidOperationException("Знаков после запятой допустимо от -5 до 10");
                }

                break;
            case "excdev":
            case "compdev":
            case "excmin":
            case "excmax":
            case "compmin":
            case "compmax":
                if (Convert.ToDouble(value, CultureInfo.InvariantCulture) < 0)
                {
                    throw new InvalidOperationException($"{definition.Label} не может быть отрицательным");
                }

                break;
            case "excdevpercent":
            case "compdevpercent":
                var percent = Convert.ToDouble(value, CultureInfo.InvariantCulture);
                if (percent is < 0 or > 100)
                {
                    throw new InvalidOperationException($"{definition.Label} должен быть в диапазоне 0…100");
                }

                break;
        }
    }

    public async Task<PiValue> ReadSnapshotAsync(string pointName, CancellationToken cancellationToken = default)
    {
        await Task.Delay(25, cancellationToken).ConfigureAwait(false);
        lock (_sync)
        {
            var point = Find(pointName);
            var now = DateTime.Now;
            if (point.Written.Count > 0)
            {
                var last = point.Written.Last();
                if (last.Key <= now.AddMinutes(1))
                {
                    return new PiValue
                    {
                        Timestamp = last.Key,
                        Raw = last.Value,
                        Display = FormatRaw(point, last.Value),
                        IsGood = true,
                    };
                }
            }

            return new PiValue
            {
                Timestamp = now,
                Raw = point.RawValue(now),
                Display = point.FormatValue(now),
                IsGood = true,
            };
        }
    }

    public async Task<IReadOnlyList<PiValue>> ReadHistoryAsync(
        string pointName,
        DateTime start,
        DateTime end,
        HistoryMode mode,
        int maxPoints,
        CancellationToken cancellationToken = default)
    {
        await Task.Delay(70, cancellationToken).ConfigureAwait(false);
        if (end <= start)
        {
            throw new ArgumentException("Начало диапазона должно быть раньше конца");
        }

        maxPoints = maxPoints switch
        {
            <= 0 => 500,
            > 20000 => 20000,
            _ => maxPoints,
        };

        lock (_sync)
        {
            var point = Find(pointName);
            var values = new List<PiValue>(Math.Min(maxPoints, 5000));

            if (mode == HistoryMode.Plot || maxPoints < 200)
            {
                var count = Math.Clamp(maxPoints, 2, 2000);
                var step = (end - start) / (count - 1);
                for (var i = 0; i < count; i++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var time = i == count - 1 ? end : start.AddTicks((long)(step.Ticks * i));
                    var raw = point.RawValue(time);
                    values.Add(new PiValue { Timestamp = time, Raw = raw, Display = FormatRaw(point, raw), IsGood = true });
                }
            }
            else
            {
                var step = TimeSpan.FromTicks(Math.Max(TimeSpan.FromSeconds(30).Ticks, (end - start).Ticks / Math.Max(1, maxPoints)));
                string? lastDigital = null;
                for (var time = start; time <= end && values.Count < maxPoints; time = time.Add(step))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var jitter = (time.Ticks % 7) * 37;
                    var stamped = time.AddTicks(jitter % Math.Max(1, step.Ticks / 4));
                    if (stamped > end)
                    {
                        break;
                    }

                    var raw = point.RawValue(stamped);
                    if (point.PointType == "Digital")
                    {
                        var state = raw?.ToString() ?? "";
                        if (string.Equals(state, lastDigital, StringComparison.Ordinal))
                        {
                            continue;
                        }

                        lastDigital = state;
                    }

                    values.Add(new PiValue { Timestamp = stamped, Raw = raw, Display = FormatRaw(point, raw), IsGood = true });
                }
            }

            // Apply interactive writes on top of generated history.
            foreach (var written in point.Written)
            {
                if (written.Key < start || written.Key > end)
                {
                    continue;
                }

                values.Add(new PiValue
                {
                    Timestamp = written.Key,
                    Raw = written.Value,
                    Display = FormatRaw(point, written.Value),
                    IsGood = true,
                });
            }

            return values.OrderBy(v => v.Timestamp).Take(maxPoints).ToList();
        }
    }

    public async Task WriteValueAsync(
        string pointName,
        string value,
        DateTime timestamp,
        WriteMode mode,
        CancellationToken cancellationToken = default)
    {
        await Task.Delay(40, cancellationToken).ConfigureAwait(false);
        lock (_sync)
        {
            var point = Find(pointName);
            var raw = ParseValue(point, value);
            if (mode == WriteMode.Insert && point.Written.ContainsKey(timestamp))
            {
                throw new InvalidOperationException($"Значение на {timestamp:dd.MM.yyyy HH:mm:ss.fff} уже существует (Insert)");
            }

            point.Written[timestamp] = raw;

            // Keep the last 2000 interactive writes per point.
            while (point.Written.Count > 2000)
            {
                point.Written.RemoveAt(0);
            }
        }
    }

    private static object ParseValue(DemoPoint point, string value)
    {
        value = value.Trim();
        switch (point.PointType)
        {
            case "Digital":
                if (!point.DigitalStates.Contains(value, StringComparer.OrdinalIgnoreCase))
                {
                    throw new InvalidOperationException(
                        $"«{value}» не является состоянием этой точки. Допустимо: {string.Join(", ", point.DigitalStates)}");
                }

                return point.DigitalStates.First(s => string.Equals(s, value, StringComparison.OrdinalIgnoreCase));

            case "Int32":
            case "Int16":
                if (!long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var l))
                {
                    throw new InvalidOperationException($"«{value}» не целое число");
                }

                return l;

            case "String":
                return value;

            case "Timestamp":
                if (!DateTime.TryParse(value, CultureInfo.CurrentCulture, DateTimeStyles.None, out var dt) &&
                    !DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.None, out dt))
                {
                    throw new InvalidOperationException($"«{value}» не дата/время");
                }

                return dt;

            default:
                if (!double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var d))
                {
                    throw new InvalidOperationException($"«{value}» не число");
                }

                return d;
        }
    }

    private static string FormatRaw(DemoPoint point, object? raw)
    {
        return raw switch
        {
            null => "",
            double d => DemoDataFactory.FormatNumber(d, point.DisplayDigits),
            float f => DemoDataFactory.FormatNumber(f, point.DisplayDigits),
            _ => AttributeCatalog.FormatValue(raw),
        };
    }

    public Task<SecuritySnapshot> LoadSecurityAsync(CancellationToken cancellationToken = default)
    {
        lock (_sync)
        {
            var snapshot = new SecuritySnapshot
            {
                Identities = _identities.ToList(),
                Mappings = _mappings.ToList(),
                DatabaseSecurity = new List<PiDatabaseSecurityInfo>
                {
                    new() { Name = "PI Data Archive", SecurityString = "p:read=piadmin,piuser;w=piadmin,pisystem" },
                    new() { Name = "PI Point", SecurityString = "p:read=piadmin,piuser;w=piadmin,piengineer" },
                    new() { Name = "PI User", SecurityString = "p:read=piadmin;w=piadmin" },
                },
            };
            return Task.FromResult(snapshot);
        }
    }

    public Task CreateIdentityAsync(string name, string type, CancellationToken cancellationToken = default)
    {
        lock (_sync)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                throw new InvalidOperationException("Имя идентичности не может быть пустым");
            }

            if (_identities.Any(i => string.Equals(i.Name, name, StringComparison.OrdinalIgnoreCase)))
            {
                throw new InvalidOperationException($"Идентичность «{name}» уже существует");
            }

            var normalized = type switch
            {
                "PIUser" or "PIGroup" or "PIIdentity" => type,
                _ => "PIIdentity",
            };

            _identities.Add(new PiIdentityInfo
            {
                Name = name.Trim(),
                Id = _identities.Count + 100,
                Type = normalized,
                Enabled = true,
                Description = "Создано в PI SMT Lite (демо)",
                Members = Array.Empty<string>(),
            });
        }

        return Task.CompletedTask;
    }

    public Task DeleteIdentityAsync(string name, CancellationToken cancellationToken = default)
    {
        lock (_sync)
        {
            var identity = _identities.FirstOrDefault(i => string.Equals(i.Name, name, StringComparison.OrdinalIgnoreCase))
                           ?? throw new InvalidOperationException($"Идентичность «{name}» не найдена");
            if (string.Equals(identity.Name, "piadmin", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("piadmin удалить нельзя");
            }

            _identities.Remove(identity);
        }

        return Task.CompletedTask;
    }

    public Task SetIdentityEnabledAsync(string name, bool enabled, CancellationToken cancellationToken = default)
    {
        lock (_sync)
        {
            var index = _identities.FindIndex(i => string.Equals(i.Name, name, StringComparison.OrdinalIgnoreCase));
            if (index < 0)
            {
                throw new InvalidOperationException($"Идентичность «{name}» не найдена");
            }

            _identities[index] = Clone(_identities[index], enabled: enabled);
        }

        return Task.CompletedTask;
    }

    public Task AddIdentityMemberAsync(string identityName, string memberName, CancellationToken cancellationToken = default)
    {
        lock (_sync)
        {
            var index = _identities.FindIndex(i => string.Equals(i.Name, identityName, StringComparison.OrdinalIgnoreCase));
            if (index < 0)
            {
                throw new InvalidOperationException($"Идентичность «{identityName}» не найдена");
            }

            var identity = _identities[index];
            if (identity.Members.Contains(memberName, StringComparer.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException($"«{memberName}» уже входит в «{identityName}»");
            }

            var members = identity.Members.ToList();
            members.Add(memberName);
            _identities[index] = Clone(identity, members: members);
        }

        return Task.CompletedTask;
    }

    public Task RemoveIdentityMemberAsync(string identityName, string memberName, CancellationToken cancellationToken = default)
    {
        lock (_sync)
        {
            var index = _identities.FindIndex(i => string.Equals(i.Name, identityName, StringComparison.OrdinalIgnoreCase));
            if (index < 0)
            {
                throw new InvalidOperationException($"Идентичность «{identityName}» не найдена");
            }

            var identity = _identities[index];
            _identities[index] = Clone(identity, members: identity.Members.Where(m => !string.Equals(m, memberName, StringComparison.OrdinalIgnoreCase)).ToList());
        }

        return Task.CompletedTask;
    }

    public Task CreateMappingAsync(string name, string principal, string identity, string type, CancellationToken cancellationToken = default)
    {
        lock (_sync)
        {
            if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(principal) || string.IsNullOrWhiteSpace(identity))
            {
                throw new InvalidOperationException("Имя, principal и identity обязательны");
            }

            if (_mappings.Any(m => string.Equals(m.Name, name, StringComparison.OrdinalIgnoreCase)))
            {
                throw new InvalidOperationException($"Маппинг «{name}» уже существует");
            }

            _mappings.Add(new PiMappingInfo
            {
                Name = name.Trim(),
                Principal = principal.Trim(),
                Identity = identity.Trim(),
                Type = type is "Windows" or "Role" or "ClientCredential" or "OIDC" ? type : "Windows",
                Enabled = true,
            });
        }

        return Task.CompletedTask;
    }

    public Task DeleteMappingAsync(string name, CancellationToken cancellationToken = default)
    {
        lock (_sync)
        {
            var mapping = _mappings.FirstOrDefault(m => string.Equals(m.Name, name, StringComparison.OrdinalIgnoreCase))
                          ?? throw new InvalidOperationException($"Маппинг «{name}» не найден");
            _mappings.Remove(mapping);
        }

        return Task.CompletedTask;
    }

    public Task SetMappingEnabledAsync(string name, bool enabled, CancellationToken cancellationToken = default)
    {
        lock (_sync)
        {
            var index = _mappings.FindIndex(m => string.Equals(m.Name, name, StringComparison.OrdinalIgnoreCase));
            if (index < 0)
            {
                throw new InvalidOperationException($"Маппинг «{name}» не найден");
            }

            var mapping = _mappings[index];
            _mappings[index] = new PiMappingInfo
            {
                Name = mapping.Name,
                Principal = mapping.Principal,
                Identity = mapping.Identity,
                Type = mapping.Type,
                Enabled = enabled,
                Description = mapping.Description,
            };
        }

        return Task.CompletedTask;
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
        DemoPoint? template = null;
        if (!string.IsNullOrWhiteSpace(request.SourceTemplate))
        {
            lock (_sync)
            {
                template = _byName.TryGetValue(request.SourceTemplate, out var found) ? found : null;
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

            lock (_sync)
            {
                if (_byName.ContainsKey(name))
                {
                    failed.Add(name);
                    errors.Add($"{name}: точка уже существует");
                    continue;
                }

                try
                {
                    var point = CreatePointFrom(name, template, request.Attributes);
                    _points.Add(point);
                    _byName[name] = point;
                    created.Add(name);
                }
                catch (Exception ex)
                {
                    failed.Add(name);
                    errors.Add($"{name}: {ex.Message}");
                }
            }
        }

        progress?.Report(new BulkProgress { Done = request.Names.Count, Total = request.Names.Count });
        await Task.CompletedTask;
        return new BulkCreateResult { Created = created, Failed = failed, Errors = errors };
    }

    private DemoPoint CreatePointFrom(string name, DemoPoint? template, IReadOnlyDictionary<string, string?> overrides)
    {
        var attributes = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
        var pointType = template?.PointType ?? "Float32";
        var pointClass = template?.PointClass ?? "classic";
        var units = template?.Units ?? "";
        var period = template?.PeriodMinutes ?? 60;
        var baseValue = template?.BaseValue ?? 50;
        var amplitude = template?.Amplitude ?? 10;
        var phase = Random.Shared.NextDouble() * Math.PI * 2;
        var states = template?.DigitalStates ?? (pointType == "Digital" ? new[] { "RUN", "STOP" } : Array.Empty<string>());

        foreach (var attribute in DemoDataFactory.AttributeNames)
        {
            attributes[attribute] = template?.Attributes.TryGetValue(attribute, out var inherited) == true ? inherited : null;
        }

        if (template is null)
        {
            foreach (var attribute in DemoDataFactory.AttributeNames)
            {
                attributes[attribute] = attribute switch
                {
                    "Descriptor" => "Создано в PI SMT Lite",
                    "PointType" => pointType,
                    "PointClass" => pointClass,
                    "EngUnits" => units,
                    "Compressing" => true,
                    "Step" => false,
                    "Zero" => 0.0,
                    "Span" => 100.0,
                    "DisplayDigits" => 2,
                    "ConversionFactor" => 1.0,
                    "ExcDev" => 0.5,
                    "CompDev" => 1.0,
                    "ExcDevPercent" => 0.5,
                    "CompDevPercent" => 1.0,
                    "ExcMin" => 0,
                    "ExcMax" => 0,
                    "CompMin" => 0,
                    "CompMax" => 0,
                    "Scan" => true,
                    "Shutdown" => false,
                    "CreationDate" => DateTime.Now.ToString("dd.MM.yyyy HH:mm:ss", CultureInfo.InvariantCulture),
                    "Creator" => "demo\\operator",
                    "Changer" => "demo\\operator",
                    "ChangeDate" => DateTime.Now.ToString("dd.MM.yyyy HH:mm:ss", CultureInfo.InvariantCulture),
                    "Future" => false,
                    "DigitalSet" => pointType == "Digital" ? "states" : "",
                    _ => "",
                };
            }
        }

        attributes["Descriptor"] = $"{Path.GetFileNameWithoutExtension(name)} — создано пакетно";
        attributes["PointType"] = pointType;
        attributes["PointClass"] = pointClass;
        attributes["EngUnits"] = units;

        foreach (var pair in overrides)
        {
            var definition = AttributeCatalog.Describe(pair.Key);
            if (!definition.Editable)
            {
                throw new InvalidOperationException($"Атрибут «{definition.Label}» нельзя задать при создании");
            }

            if (!AttributeCatalog.TryConvert(definition, pair.Value, out var converted, out var error))
            {
                throw new InvalidOperationException($"{definition.Label}: {error}");
            }

            var key = DemoDataFactory.AttributeNames.FirstOrDefault(a => string.Equals(a, pair.Key, StringComparison.OrdinalIgnoreCase)) ?? pair.Key;
            attributes[key] = converted;
        }

        if (attributes.TryGetValue("PointType", out var pt) && pt is string pointTypeValue)
        {
            pointType = pointTypeValue;
        }

        if (pointType == "Digital")
        {
            states = states.Length > 0 ? states : new[] { "RUN", "STOP" };
            attributes["DigitalSet"] = "states";
            attributes["Span"] = 0.0;
            attributes["EngUnits"] = "";
        }

        return new DemoPoint
        {
            Name = name,
            Id = _nextId++,
            PointType = pointType,
            PointClass = pointClass,
            Attributes = attributes,
            PeriodMinutes = period,
            BaseValue = baseValue,
            Amplitude = amplitude,
            Phase = phase,
            DigitalStates = states,
        };
    }

    private static List<PiIdentityInfo> BuildIdentities()
    {
        return new List<PiIdentityInfo>
        {
            new() { Name = "piadmin", Id = 1, Type = "PIIdentity", Enabled = true, Description = "Администратор PI", Members = new[] { "admin" } },
            new() { Name = "piengineer", Id = 2, Type = "PIIdentity", Enabled = true, Description = "Инженер КИПиА", Members = new[] { "ivanov", "petrov" } },
            new() { Name = "pioperator", Id = 3, Type = "PIIdentity", Enabled = true, Description = "Оператор смены", Members = new[] { "operator1", "operator2", "operator3" } },
            new() { Name = "piuser", Id = 4, Type = "PIIdentity", Enabled = true, Description = "Чтение данных", Members = Array.Empty<string>() },
            new() { Name = "Plant Operators", Id = 5, Type = "PIGroup", Enabled = true, Description = "Группа операторов площадки", Members = new[] { "pioperator" } },
            new() { Name = "Contractors", Id = 6, Type = "PIGroup", Enabled = false, Description = "Подрядчики (доступ отключён)", Members = Array.Empty<string>() },
            new() { Name = "ivanov", Id = 7, Type = "PIUser", Enabled = true, Description = "Сергей Иванов", Members = Array.Empty<string>() },
            new() { Name = "petrov", Id = 8, Type = "PIUser", Enabled = true, Description = "Алексей Петров", Members = Array.Empty<string>() },
        };
    }

    private static List<PiMappingInfo> BuildMappings()
    {
        return new List<PiMappingInfo>
        {
            new() { Name = "Windows Admins", Principal = "BUILTIN\\Administrators", Identity = "piadmin", Type = "Windows", Enabled = true },
            new() { Name = "Shift Operators", Principal = "PLANT\\ShiftOperators", Identity = "pioperator", Type = "Windows", Enabled = true },
            new() { Name = "Engineering", Principal = "PLANT\\KIPiA", Identity = "piengineer", Type = "Windows", Enabled = true },
            new() { Name = "Contractors", Principal = "PLANT\\Contractors", Identity = "Contractors", Type = "Windows", Enabled = false },
        };
    }

    private static PiIdentityInfo Clone(PiIdentityInfo source, bool? enabled = null, IReadOnlyList<string>? members = null)
    {
        return new PiIdentityInfo
        {
            Name = source.Name,
            Id = source.Id,
            Type = source.Type,
            Enabled = enabled ?? source.Enabled,
            Description = source.Description,
            Members = members ?? source.Members,
        };
    }

    private static PiPointSummary ToSummary(DemoPoint point)
    {
        return new PiPointSummary
        {
            Name = point.Name,
            Id = point.Id,
            PointType = point.PointType,
            PointClass = point.PointClass,
            Descriptor = point.Attributes.TryGetValue("Descriptor", out var descriptor) ? descriptor?.ToString() ?? "" : "",
            EngUnits = point.Units,
            InstrumentTag = point.Attributes.TryGetValue("InstrumentTag", out var instrument) ? instrument?.ToString() ?? "" : "",
            SourceTag = point.Attributes.TryGetValue("SourceTag", out var source) ? source?.ToString() ?? "" : "",
        };
    }

    private DemoPoint Find(string pointName)
    {
        if (_byName.TryGetValue(pointName, out var point))
        {
            return point;
        }

        throw new KeyNotFoundException($"Точка «{pointName}» не найдена");
    }

    public ValueTask DisposeAsync()
    {
        IsConnected = false;
        return ValueTask.CompletedTask;
    }
}
