using System.Globalization;
using SmartSentinelEye.EventIngestion.Application.Ingress;
using SmartSentinelEye.EventIngestion.Domain.Event;

namespace SmartSentinelEye.Architecture.Tests;

/// <summary>
/// The broker's offline queue must hold what ingest rides out. It reads two
/// repository files, not the running broker; the live behaviour is
/// <c>OutageRecoveryIntegrationTests</c>' job.
/// </summary>
public class MosquittoQueueLimitTests
{
    // The rated rate per broker, which is one subscriber client.
    private const int RatedEventsPerSecond = 1_000;

    // A typical event body on the wire.
    private const int AverageBodyBytes = 512;

    // Mosquitto's per-message bookkeeping, excluding the body.
    private const int PerMessageFloorBytes = 168;

    private const long MebibyteBytes = 1024L * 1024;

    // What a queued message costs against memory_limit beyond its payload, measured on the pinned broker.
    private const int PerMessageAccountedBytes = 320;

    // What the broker process holds outside memory_limit: allocator overhead, binaries, the auth plugin.
    private const long UntrackedMebibytes = 64;

    [Fact]
    public void The_broker_queue_holds_the_ingest_retry_window_at_the_rated_rate()
    {
        var window = new IngestRetryOptions().MaximumRetryWindow;
        var required = (long)(window.TotalSeconds * RatedEventsPerSecond);

        var configured = ReadInteger("max_queued_messages");

        configured.ShouldNotBeNull(
            $"{ConfPath()} sets no max_queued_messages, so mosquitto 2.0.18's default of 1000 applies: "
            + $"the broker drops QoS 1 deliveries past 1000 queued, far short of the {window.TotalSeconds:0} s "
            + $"retry window at {RatedEventsPerSecond}/s = {required} messages.");
        configured.Value.ShouldBeGreaterThan(
            0,
            $"max_queued_messages 0 means unlimited in {ConfPath()}; the queue must stay bounded.");
        ((long)configured.Value).ShouldBeGreaterThanOrEqualTo(
            required,
            $"max_queued_messages in {ConfPath()} must hold the {window.TotalSeconds:0} s retry window at "
            + $"{RatedEventsPerSecond}/s = {required} messages.");
    }

    [Fact]
    public void The_broker_queue_has_a_byte_bound_the_count_reaches_first()
    {
        var queuedMessages = ReadInteger("max_queued_messages");
        var queuedBytes = ReadInteger("max_queued_bytes");

        queuedBytes.ShouldNotBeNull(
            $"{ConfPath()} sets no max_queued_bytes (or not as a plain integer; mosquitto reads it with "
            + "atoi, so 256MB would be 256 bytes). Unset means no byte bound at all, so the queue's memory "
            + "is unbounded.");
        queuedBytes.Value.ShouldBeGreaterThan(
            0,
            $"max_queued_bytes 0 means unlimited in {ConfPath()}; the memory must stay bounded.");

        queuedMessages.ShouldNotBeNull($"{ConfPath()} sets no max_queued_messages to compare the byte bound with.");
        var needed = queuedMessages.Value * (long)AverageBodyBytes;
        ((long)queuedBytes.Value).ShouldBeGreaterThanOrEqualTo(
            needed,
            $"max_queued_bytes in {ConfPath()} must be at least max_queued_messages {queuedMessages.Value} x "
            + $"{AverageBodyBytes} B = {needed}, or the byte bound trips before the count does.");
    }

    [Fact]
    public void The_deploy_sketch_gives_the_broker_memory_for_its_full_queue()
    {
        var queuedMessages = ReadInteger("max_queued_messages");
        var queuedBytes = ReadInteger("max_queued_bytes");

        queuedBytes.ShouldNotBeNull(
            $"{ConfPath()} sets no max_queued_bytes, so the broker's queue memory is unbounded and no "
            + $"limit in {ValuesPath()} can hold it.");
        queuedMessages.ShouldNotBeNull($"{ConfPath()} sets no max_queued_messages to size the memory limit by.");

        var limitMebibytes = ReadMemoryLimitMebibytes();
        var needed = queuedBytes.Value + (queuedMessages.Value * (long)PerMessageFloorBytes);

        (limitMebibytes * MebibyteBytes).ShouldBeGreaterThanOrEqualTo(
            needed,
            $"resources.limits.memory in {ValuesPath()} is {limitMebibytes} Mi but must hold max_queued_bytes "
            + $"{queuedBytes.Value} + max_queued_messages {queuedMessages.Value} x {PerMessageFloorBytes} B = {needed} bytes.");
    }

    // Mosquitto treats 0 and 65535 as "no in-flight limit": every delivery is sent at once, so nothing is
    // ever queued and both queue limits go inert.
    [Fact]
    public void The_broker_keeps_a_finite_in_flight_window_the_queue_can_stand_behind()
    {
        var inFlight = ReadInteger("max_inflight_messages");
        var queuedMessages = ReadInteger("max_queued_messages");

        inFlight.ShouldNotBeNull(
            $"{ConfPath()} sets no max_inflight_messages, so mosquitto 2.0.18's default of 20 applies and "
            + "the deferred acknowledgement caps ingest far below the rated rate.");
        inFlight.Value.ShouldBeInRange(
            1,
            65534,
            $"max_inflight_messages {inFlight.Value} in {ConfPath()} means unlimited to mosquitto (0 and 65535): "
            + "nothing would queue, so max_queued_messages and max_queued_bytes would never apply.");

        queuedMessages.ShouldNotBeNull($"{ConfPath()} sets no max_queued_messages to compare the in-flight window with.");
        queuedMessages.Value.ShouldBeGreaterThanOrEqualTo(
            inFlight.Value,
            $"max_queued_messages {queuedMessages.Value} in {ConfPath()} is below max_inflight_messages {inFlight.Value}.");
    }

    [Fact]
    public void The_deploy_sketch_states_the_brokers_memory_limit_exactly_once()
    {
        // A YAML load keeps the last duplicate key and the memory guard reads the first,
        // so with two lines they would size the broker from different values.
        var memoryLines = MemoryLimitQuantities();

        memoryLines.Count.ShouldBe(
            1,
            $"resources.limits in {ValuesPath()} states memory {memoryLines.Count} times "
            + $"({string.Join(", ", memoryLines)}); state it once.");
    }

    [Fact]
    public void The_brokers_own_memory_limit_leaves_room_for_its_full_queue()
    {
        var configured = ReadOptionValue("memory_limit");
        if (configured is null)
        {
            return;
        }

        // Mosquitto reads memory_limit with atol, which would truncate "512MB" to 512.
        long.TryParse(configured, NumberStyles.None, CultureInfo.InvariantCulture, out var memoryLimit)
            .ShouldBeTrue($"memory_limit in {ConfPath()} is '{configured}', which is not a plain non-negative integer.");
        if (memoryLimit == 0)
        {
            return;
        }

        var queuedMessages = ReadInteger("max_queued_messages");
        var queuedBytes = ReadInteger("max_queued_bytes");
        queuedMessages.ShouldNotBeNull($"{ConfPath()} sets memory_limit but no max_queued_messages to check it against.");
        queuedBytes.ShouldNotBeNull($"{ConfPath()} sets memory_limit but no max_queued_bytes to check it against.");

        var needed = queuedBytes.Value + (queuedMessages.Value * (long)PerMessageFloorBytes);
        memoryLimit.ShouldBeGreaterThanOrEqualTo(
            needed,
            $"memory_limit {memoryLimit} in {ConfPath()} denies allocations before the queue is full: it must hold "
            + $"max_queued_bytes {queuedBytes.Value} + max_queued_messages {queuedMessages.Value} x "
            + $"{PerMessageFloorBytes} B = {needed} bytes, or mosquitto drops the message and disconnects the client.");
    }

    // max_queued_bytes does not cover a client's unwritten packets, so only memory_limit bounds those.
    [Fact]
    public void The_broker_bounds_its_own_memory_between_its_full_queue_and_the_pod()
    {
        var memoryLimit = ReadInteger("memory_limit");
        var queuedMessages = ReadInteger("max_queued_messages");
        var queuedBytes = ReadInteger("max_queued_bytes");

        memoryLimit.ShouldNotBeNull(
            $"{ConfPath()} sets no memory_limit, so a client that stops reading can grow the broker until "
            + "the pod is OOM-killed.");
        queuedMessages.ShouldNotBeNull($"{ConfPath()} sets no max_queued_messages to size memory_limit by.");
        queuedBytes.ShouldNotBeNull($"{ConfPath()} sets no max_queued_bytes to size memory_limit by.");

        var fullQueue = queuedBytes.Value + (queuedMessages.Value * (long)PerMessageAccountedBytes);
        var podCeiling = (ReadMemoryLimitMebibytes() - UntrackedMebibytes) * MebibyteBytes;

        ((long)memoryLimit.Value).ShouldBeInRange(
            fullQueue,
            podCeiling,
            $"memory_limit in {ConfPath()} must hold a full queue ({fullQueue} bytes) and leave "
            + $"{UntrackedMebibytes} Mi of the pod's memory in {ValuesPath()}; 0 means unlimited.");
    }

    [Fact]
    public void The_broker_refuses_a_message_far_larger_than_any_event_but_none_an_event_can_be()
    {
        var configured = ReadInteger("message_size_limit");

        configured.ShouldNotBeNull(
            $"{ConfPath()} sets no message_size_limit, so one message may be 256 MB: enough to exhaust the "
            + "broker or event-ingestion.");
        configured.Value.ShouldBeInRange(
            Payload.MaximumBytes,
            4 * Payload.MaximumBytes,
            $"message_size_limit in {ConfPath()} must admit the largest event body ({Payload.MaximumBytes} B) "
            + "and stay within four times that; 0 means unlimited.");
    }

    [Fact]
    public void The_broker_saves_its_queue_at_least_every_minute()
    {
        var interval = ReadInteger("autosave_interval");

        interval.ShouldNotBeNull(
            $"{ConfPath()} sets no autosave_interval, so the broker saves its queue every 30 minutes and a "
            + "crash loses events it has already acknowledged.");
        interval.Value.ShouldBeInRange(1, 60, $"autosave_interval in {ConfPath()}; 0 means only on a clean exit.");
    }

    // Mosquitto skips blank and comment lines, takes the first two tokens, and the last occurrence wins.
    // Parsed strictly: atoi would truncate "256MB" to 256 and wrap past int.MaxValue.
    private static int? ReadInteger(string option)
    {
        string? value = null;
        foreach (var line in File.ReadAllLines(ConfPath()))
        {
            var trimmed = line.Trim();
            if (trimmed.Length == 0 || trimmed.StartsWith('#'))
            {
                continue;
            }

            var tokens = trimmed.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
            if (tokens.Length >= 2 && tokens[0] == option)
            {
                value = tokens[1];
            }
        }

        if (value is null)
        {
            return null;
        }

        int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed)
            .ShouldBeTrue($"{option} in {ConfPath()} is '{value}', which is not a plain non-negative integer that fits int.");
        return parsed;
    }

    private static long ReadMemoryLimitMebibytes()
    {
        var inResources = false;
        var inLimits = false;
        foreach (var line in File.ReadAllLines(ValuesPath()))
        {
            var trimmed = line.Trim();
            if (trimmed.Length == 0 || trimmed.StartsWith('#'))
            {
                continue;
            }

            var indented = line.StartsWith(' ');
            if (!indented)
            {
                inResources = trimmed.StartsWith("resources:", StringComparison.Ordinal);
                inLimits = false;
                continue;
            }

            if (!inResources)
            {
                continue;
            }

            if (trimmed.EndsWith(':'))
            {
                inLimits = trimmed == "limits:";
                continue;
            }

            if (inLimits && trimmed.StartsWith("memory:", StringComparison.Ordinal))
            {
                var quantity = trimmed["memory:".Length..].Split('#')[0].Trim().Trim('"', '\'');
                return ToMebibytes(quantity);
            }
        }

        throw new InvalidOperationException($"no resources.limits.memory found in {ValuesPath()}");
    }

    private static string? ReadOptionValue(string option)
    {
        string? value = null;
        foreach (var line in File.ReadAllLines(ConfPath()))
        {
            var trimmed = line.Trim();
            if (trimmed.Length == 0 || trimmed.StartsWith('#'))
            {
                continue;
            }

            var tokens = trimmed.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
            if (tokens.Length >= 2 && tokens[0] == option)
            {
                value = tokens[1];
            }
        }

        return value;
    }

    private static List<string> MemoryLimitQuantities()
    {
        List<string> quantities = [];
        var inResources = false;
        var inLimits = false;
        foreach (var line in File.ReadAllLines(ValuesPath()))
        {
            var trimmed = line.Trim();
            if (trimmed.Length == 0 || trimmed.StartsWith('#'))
            {
                continue;
            }

            if (!line.StartsWith(' '))
            {
                inResources = trimmed.StartsWith("resources:", StringComparison.Ordinal);
                inLimits = false;
            }
            else if (inResources && trimmed.EndsWith(':'))
            {
                inLimits = trimmed == "limits:";
            }
            else if (inResources && inLimits && trimmed.StartsWith("memory:", StringComparison.Ordinal))
            {
                quantities.Add(trimmed["memory:".Length..].Split('#')[0].Trim());
            }
        }

        return quantities;
    }

    private static long ToMebibytes(string quantity)
    {
        if (quantity.EndsWith("Gi", StringComparison.Ordinal))
        {
            return long.Parse(quantity[..^2], CultureInfo.InvariantCulture) * 1024;
        }

        if (quantity.EndsWith("Mi", StringComparison.Ordinal))
        {
            return long.Parse(quantity[..^2], CultureInfo.InvariantCulture);
        }

        throw new InvalidOperationException($"memory quantity '{quantity}' in {ValuesPath()} is neither Mi nor Gi");
    }

    private static string ConfPath() =>
        Path.Combine(RepositorySource.Root().FullName, "src", "AppHost", "mosquitto", "mosquitto.conf");

    private static string ValuesPath() =>
        Path.Combine(RepositorySource.Root().FullName, "deploy", "helm", "mosquitto", "values.yaml");
}
