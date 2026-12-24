using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using System.Data;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using System.IO.Compression;
using System.IO.Pipelines;
using System.Net.Http;
using System.Net.ServerSentEvents;
using System.Net.WebSockets;
using Zero.Logging;

static class OptionalLibraries
{
    [Prove, NoAlloc]
    static bool SessionActive(long start, long now, long lifetime)
    {
        Prove.Assume(lifetime > 0);
        bool live = Access.Active(start, now, lifetime);
        if (start < 0 || now < start) return !live;
        if (start > long.MaxValue - lifetime) return live;
        return live == (now < checked(start + lifetime));
    }

    [Prove, NoAlloc]
    static bool AuthorizationDecision(bool authenticated, bool allowed)
    {
        int code = Access.Decision(authenticated, allowed);
        return (code == 0) == (authenticated && allowed) &&
            (code == 401) == !authenticated && (code == 403) == (authenticated && !allowed);
    }

    [Prove, NoAlloc]
    static bool SessionOrigin(bool safeMethod, bool upgrade, bool matches)
    {
        bool accepted = Access.AcceptOrigin(safeMethod, upgrade, matches);
        return (!safeMethod || upgrade) ? accepted == matches : accepted;
    }

    [Prove, NoAlloc]
    static bool CookieValueSlice(int length, int equals)
    {
        Prove.Assume(length >= 0);
        int start = CookieRules.ValueStart(length, equals);
        if (start < 0) return equals <= 0 || equals >= length;
        return start > 1 && start <= length && start - 1 == equals &&
            checked(start + (length - start)) == length;
    }

    [Prove, NoAlloc]
    static bool CookieSlotBounds(int host, int path, int site, int pair)
    {
        Prove.Assume(host >= 0 && path >= 0 && site >= 0 && pair >= 0);
        if (!CookieRules.Fits(4096, host, path, site, pair))
            return (long)host + path + site + pair > 4096;
        int end = checked(host + path + site + pair);
        return end >= 0 && end <= 4096;
    }

    [Prove, NoAlloc]
    static bool CookieRequirements(bool secure, bool httpOnly, bool root, bool domain,
        bool partitioned, bool none, bool securePrefix, bool hostPrefix, bool httpPrefix)
    {
        bool valid = CookieRules.Accept(secure, httpOnly, root, domain, partitioned, none,
            securePrefix, hostPrefix, httpPrefix);
        if (!secure && (partitioned || none || securePrefix || hostPrefix || httpPrefix)) return !valid;
        if (hostPrefix && (domain || !root)) return !valid;
        if (httpPrefix && !httpOnly) return !valid;
        return valid;
    }

    [Prove, NoAlloc]
    static bool CookieIsolation(bool secure, bool https, bool none, bool sameSite,
        bool partitioned, bool matchesPartition)
    {
        bool send = CookieRules.CanSend(secure, https, none, sameSite, partitioned, matchesPartition);
        if (partitioned && !matchesPartition) return !send;
        if (secure && !https) return !send;
        if (sameSite) return send;
        // Only SameSite=None can accompany a cross-site subrequest.
        return send == none;
    }

    [Prove, NoAlloc]
    static bool ConfigurationChildOrder(int a, int b, int c)
    {
        int ab = ConfigurationKeys.CompareNumbers(a, b);
        int bc = ConfigurationKeys.CompareNumbers(b, c);
        long difference = (long)a - b;
        return (ab < 0) == (difference < 0) && (ab == 0) == (a == b) &&
            ab == -ConfigurationKeys.CompareNumbers(b, a) &&
            (ab > 0 || bc > 0 || ConfigurationKeys.CompareNumbers(a, c) <= 0);
    }

    // The slices consume the token exactly, including an empty key or value.
    [Prove, NoAlloc]
    static bool ConfigurationArgumentSlices(int length, int prefix, int equals)
    {
        Prove.Assume(length >= 0 && prefix >= 0 && prefix <= length);
        Prove.Assume(equals == -1 || (equals >= prefix && equals < length));
        int key = ConfigurationKeys.KeyLength(length, prefix, equals);
        if (key < 0) return prefix == 0 && equals == -1;
        int end = checked(prefix + key);
        if (equals == -1) return prefix > 0 && end == length;
        int value = checked(end + 1);
        return end == equals && value <= length &&
            checked(value + (length - value)) == length;
    }

    [Prove, NoAlloc]
    static bool LogRecordFits(int used, int count, int capacity)
    {
        Prove.Assume(capacity >= 0);
        int end = LogBuffer.Advance(used, count, capacity);
        if (end < 0)
            return end == -1 && (used < 0 || count < 0 || (long)used + count + 2 > capacity);
        return used >= 0 && count >= 0 && end == checked(used + count) &&
            checked(end + 2) <= capacity;
    }

    static int HexDigit(byte c) => c >= '0' && c <= '9' ? c - '0' :
        c >= 'A' && c <= 'F' ? c - 'A' + 10 : -1;

    [Prove, NoAlloc]
    static bool LogEscapeRoundTrip(System.Span<byte> output, int used, char c)
    {
        int end = LogBuffer.Escape(output, used, c);
        if (used < 0 || (long)used + 8 > output.Length) return end == -1;
        if (end != checked(used + 6)) return false;
        int a = HexDigit(output[used + 2]), b = HexDigit(output[used + 3]);
        int d = HexDigit(output[used + 4]), e = HexDigit(output[used + 5]);
        return output[used] == '\\' && output[used + 1] == 'u' &&
            (a | b | d | e) >= 0 && (a << 12 | b << 8 | d << 4 | e) == c;
    }

    // After an accepted write the updated position fits in a classic ZIP
    // directory field and cannot be mistaken for a ZIP64 marker.
    [Prove]
    static bool ZipPositionFits(long position, int count)
    {
        Prove.Assume(count >= 0);
        if (!Zip32.CanAppendZipData(position, count)) return true;
        return checked((uint)(position + count)) < uint.MaxValue;
    }

    // The old guard could accept a stream starting near long.MaxValue.
    [ProveFails("returns false")]
    static bool ZipUncheckedEnd(long position, int count)
    {
        Prove.Assume(position >= 0 && count >= 0);
        if (position + count >= uint.MaxValue) return true;
        return Zip32.CanAppendZipData(position, count);
    }

    [Prove]
    static bool CacheAdditionFits(long used, long size, long limit)
    {
        Prove.Assume(used >= 0 && size >= 0 && limit >= 0);
        if (!CacheCapacity.FitsCacheLimit(used, size, limit)) return true;
        return checked(used + size) <= limit;
    }

    // An accepted prefix can be fed to the next step. Neither step can
    // turn an oversized chunk into the zero terminator by wrapping.
    [Prove]
    static bool ChunkLengthFits(int prefix, byte next, int remaining)
    {
        Prove.Assume(prefix >= 0 && remaining >= 0);
        int high = ChunkSize.AppendChunkDigit(prefix, next >> 4, remaining);
        int length = high < 0 ? -1 : ChunkSize.AppendChunkDigit(high, next & 15, remaining);
        long expected = (long)prefix * 256 + next;
        return expected > remaining ? length == -1 : length == expected;
    }

    [Prove, NoAlloc]
    static bool ResponseReadFits(long remaining, int available, int count)
    {
        Prove.Assume(remaining >= -1 && available > 0);
        int size = ChunkSize.ReadSize(remaining, available);
        if (remaining == -1) return size == available;
        if (remaining == 0) return size == 0;
        return size > 0 && size <= available && size <= remaining &&
            (count <= 0 || count > size || checked(remaining - count) >= 0);
    }

    [Prove, NoAlloc]
    static bool EventRetryFits(long prefix, int digit)
    {
        Prove.Assume(prefix >= 0 && prefix <= EventParserBounds.MaxMilliseconds);
        Prove.Assume((uint)digit < 10);
        long ms = EventParserBounds.RetryDigit(prefix, digit);
        if (ms < 0) return checked(prefix * 10 + digit) > EventParserBounds.MaxMilliseconds;
        return checked(ms * 10000) >= 0 && ms == prefix * 10 + digit;
    }

    [Prove, NoAlloc]
    static bool EventBufferFits(int used, int count)
    {
        Prove.Assume(used >= 0 && used <= EventParserBounds.MaxBytes && count >= 0);
        int next = EventParserBounds.AppendSize(used, count);
        if (next < 0) return (long)used + count > EventParserBounds.MaxBytes;
        return next <= EventParserBounds.MaxBytes && next >= used && checked(next - used) == count;
    }

    // One UTF-16 slice makes progress and fits even at three bytes per
    // code unit. Hold a high surrogate back at a non-final boundary.
    [Prove, NoAlloc]
    static bool EventTextFits(int length, int room, bool split)
    {
        Prove.Assume(length > 0 && room >= 6);
        int take = EventStreamBounds.TextCount(length, room, split);
        return take > 0 && checked(length - take) >= 0 &&
            checked(3 * take) <= room &&
            (!split || length <= room / 3 || take < room / 3);
    }

    [Prove, NoAlloc]
    static bool EventLineAdvance(int index, int length, bool crlf)
    {
        Prove.Assume(index >= 0 && index < length && (!crlf || index < length - 1));
        int next = EventStreamBounds.AfterBreak(index, length, crlf);
        return checked(length - next) >= 0 && next > index &&
            next - index == (crlf ? 2 : 1);
    }

    // RFC 6455 section 4.1 specifies visible ASCII minus HTTP separators.
    [Prove, NoAlloc]
    static bool WebSocketProtocolToken(char c)
    {
        bool separator = c == '(' || c == ')' || c == '<' || c == '>' || c == '@' ||
            c == ',' || c == ';' || c == ':' || c == '\\' || c == '"' || c == '/' ||
            c == '[' || c == ']' || c == '?' || c == '=' || c == '{' || c == '}';
        return HttpToken.Allowed(c) == (c >= 33 && c <= 126 && !separator);
    }

    [Prove, NoAlloc]
    static bool WebSocketDuplex(int busy, int direction)
    {
        Prove.Assume((uint)busy <= 3 && (direction == 1 || direction == 2));
        int entered = WebSocketFrame.BeginOperation(busy, direction);
        if (entered < 0) return (busy & direction) != 0;
        int other = 3 - direction;
        return (busy & direction) == 0 &&
            WebSocketFrame.BeginOperation(entered, direction) == -1 &&
            (WebSocketFrame.BeginOperation(entered, other) == 3) == ((busy & other) == 0) &&
            (entered & ~direction) == busy;
    }

    [Prove, NoAlloc]
    static bool WebSocketCloseOrder(int state, int signal)
    {
        Prove.Assume((uint)state <= 4 && (signal == 1 || signal == 2 || signal == 4));
        int next = WebSocketFrame.AdvanceClose(state, signal);
        if (state >= 3) return state == next;
        if (signal == 4) return next == 4;
        return next != 0 && WebSocketFrame.AdvanceClose(next, signal) == next &&
            WebSocketFrame.AdvanceClose(next, 3 - signal) == 3;
    }

    [Prove, NoAlloc]
    static bool WebSocketFragments(int opcode, int control, bool final)
    {
        Prove.Assume(opcode == 1 || opcode == 2);
        Prove.Assume(control >= 8 && control <= 10);
        int active = WebSocketFrame.FragmentType(0, opcode, false);
        return WebSocketFrame.AllowedOpcode(control, active != 0, true, 125) &&
            !WebSocketFrame.AllowedOpcode(opcode, active != 0, final, 0) &&
            WebSocketFrame.AllowedOpcode(0, active != 0, final, 0) &&
            WebSocketFrame.FragmentType(active, 0, final) == (final ? 0 : opcode);
    }

    [Prove, NoAlloc]
    static bool WebSocketClientWrite(int length, int offset, byte second)
    {
        Prove.Assume(length >= 0 && offset >= 0 && offset <= length);
        int header = WebSocketFrame.HeaderSize(second & 127, true);
        int prefix = offset == 0 ? header : 0;
        int n = WebSocketFrame.SendChunk(length, offset, prefix);
        int end = checked(offset + n);
        return checked(prefix + n) <= WebSocketFrame.PacketSize &&
            end <= length && (end == length || n > 0) &&
            (length != 0 || prefix >= 6);
    }

    // A partial prefix always leaves room to read at least one more byte.
    [Prove, NoAlloc]
    static bool WebSocketReadAhead(byte second, int opcode, int buffered, bool masked)
    {
        Prove.Assume((uint)opcode < 16 && buffered >= 0);
        int marker = second & 127;
        if (!WebSocketFrame.AllowedOpcode(opcode, opcode == 0, true, marker)) return true;
        int header = WebSocketFrame.HeaderSize(marker, masked);
        int plain = WebSocketFrame.HeaderSize(marker, false);
        if (header != plain + (masked ? 4 : 0)) return false;
        int required = checked(header + (opcode >= 8 ? marker : 0));
        return plain >= 2 && plain <= 10 && required <= WebSocketFrame.ReadAhead &&
            (buffered >= required || checked(WebSocketFrame.ReadAhead - buffered) > 0);
    }

    // ExchangeText reserves one extra byte. At the limit a final empty
    // fragment still fits, while the first excess byte fills the buffer.
    [Prove, NoAlloc]
    static bool WebSocketReplyLimit(int limit, int used, long remaining, int read)
    {
        Prove.Assume(limit >= 0 && limit < int.MaxValue && used >= 0 && used <= limit);
        Prove.Assume(remaining >= 0);
        int capacity = checked(limit + 1);
        int room = checked(capacity - used);
        if (room < 1) return false;
        int take = WebSocketFrame.PayloadSlice(remaining, room);
        if (read < 0 || read > take) return true;
        int total = checked(used + read);
        return total <= capacity && (total == capacity) == (total > limit) &&
            (used != limit || (total == capacity) == (read != 0));
    }

    // Even a 63-bit frame can be consumed one bounded read at a time.
    [Prove, NoAlloc]
    static bool WebSocketReadFits(byte second, long extended, int capacity, int read)
    {
        Prove.Assume(capacity > 0);
        int marker = second & 127;
        long length = WebSocketFrame.PayloadLength(marker, extended);
        if (length < 0)
            return marker == 126 && (extended < 126 || extended > 65535) ||
                marker == 127 && extended < 65536;
        if (marker < 126 ? length != marker : length != extended) return false;
        int take = WebSocketFrame.PayloadSlice(length, capacity);
        if (take > capacity || take > length || take < 0) return false;
        if (length == 0) return take == 0;
        if (take == 0) return false;
        if (read <= 0 || read > take) return true;
        long left = checked(length - read);
        return left >= 0 && left < length;
    }

    // Splitting a masked payload at any byte preserves the mask phase.
    [Prove, NoAlloc]
    static bool WebSocketMaskSplit(int first, int second)
    {
        Prove.Assume(first >= 0 && second >= 0);
        int phase = WebSocketFrame.MaskIndex(0, first);
        int index = WebSocketFrame.MaskIndex(phase, second);
        return (uint)index < 4 && index == (((long)first + second) & 3);
    }

    [Prove, NoAlloc]
    static bool RequestLengthFits(int prefix, int digit, int limit)
    {
        Prove.Assume(prefix >= 0 && (uint)digit < 10 && limit >= 0);
        int length = RequestLimits.AppendDecimal(prefix, digit, limit);
        long expected = (long)prefix * 10 + digit;
        return expected > limit ? length == -1 : length == expected;
    }

    // Each accepted step fits the TCP port field and is valid input
    // for the next step. Non-decimal characters must be rejected.
    [Prove, NoAlloc]
    static bool HostPortFits(ushort prefix, char c)
    {
        int port = RequestLimits.AppendPortDigit(prefix, c);
        int digit = c - '0';
        int expected = prefix * 10 + digit;
        if ((uint)digit >= 10 || expected > 65535) return port == -1;
        return checked((ushort)port) == expected;
    }

    // Even a full idle pool must leave room for every permitted request.
    [Prove, NoAlloc]
    static bool IdleCapacity(int concurrent, int limit, int idle, int active)
    {
        Prove.Assume(concurrent >= 1 && concurrent <= 4096 && limit >= 0 && limit <= 4096);
        Prove.Assume(idle >= 0 && idle <= limit && active >= 0 && active <= concurrent);
        int capacity = RequestLimits.ConnectionCapacity(concurrent, limit);
        int free = checked(capacity - idle - active);
        return capacity <= 8192 && free >= concurrent - active &&
            (free == 0) == (idle == limit && active == concurrent);
    }

    // The longest lookahead is a match with two Huffman codes and
    // their extra bits. Reloading whole bytes can leave seven spare bits.
    [Prove, NoAlloc]
    static bool InflateMatchFits(ulong pending, int lengthCode, int lengthExtra,
        int distanceCode, int distanceExtra)
    {
        Prove.Assume(lengthCode >= 1 && lengthCode <= 15 && lengthExtra >= 0 && lengthExtra <= 5);
        Prove.Assume(distanceCode >= 1 && distanceCode <= 15 && distanceExtra >= 0 && distanceExtra <= 13);
        int offset = checked(lengthCode + lengthExtra + distanceCode);
        int bits = checked(offset + distanceExtra);
        int extra = InflateBits.Extract(pending, offset, distanceExtra);
        return bits + 7 < 64 && extra >= 0 && extra < 8192;
    }

    // The unused tail of a partially filled block must still allow at
    // most one excess byte, even when the total approaches int.MaxValue.
    [Prove, NoAlloc]
    static bool DecodedResponseFits(int limit, int full, int capacity, int filled, int read)
    {
        Prove.Assume(full >= 0 && full <= limit && capacity > 0);
        int size = DecompressionBounds.DecodeSize(checked(limit - full), capacity);
        if (size <= 0 || size > capacity) return false;
        Prove.Assume(filled >= 0 && filled < size);
        int used = checked(full + filled);
        int left = checked(limit - used);
        int room = checked(size - filled);
        if (left < 0 || room <= 0 || (long)room > (long)left + 1) return false;
        if (read < 0 || read > room) return true;
        if (read > left) return (long)used + read == (long)limit + 1;
        return checked(filled + read) <= size && checked(used + read) <= limit &&
            checked(left - read) >= 0;
    }

    static bool HexDigit(char c) => c is >= '0' and <= '9' or >= 'a' and <= 'f' or >= 'A' and <= 'F';

    [Prove, NoAlloc]
    static bool RedirectEscape(System.ReadOnlySpan<char> target, int i)
    {
        Prove.Assume(i >= 0 && i < target.Length);
        bool valid = RedirectPolicy.ValidEscape(target, i);
        if (target[i] != '%' || target.Length - i < 3) return !valid;
        return valid == (HexDigit(target[i + 1]) && HexDigit(target[i + 2]));
    }

    [Prove, NoAlloc]
    static bool RedirectDots(System.ReadOnlySpan<char> part)
    {
        int dots = RedirectPolicy.DotCount(part);
        if (part is ['.'] or ['%', '2', 'e' or 'E']) return dots == 1;
        if (part is ['.', '.'] or ['.', '%', '2', 'e' or 'E'] or
            ['%', '2', 'e' or 'E', '.'] or ['%', '2', 'e' or 'E', '%', '2', 'e' or 'E'])
            return dots == 2;
        return dots == 0;
    }

    [Prove, NoAlloc]
    static bool RedirectHops(int code, int remaining, bool post, bool getOrHead)
    {
        bool follow = RedirectPolicy.Follow(code, remaining);
        if (!follow) return remaining <= 0 || code < 300 || code > 308 ||
            (code >= 304 && code <= 306);
        int left = checked(remaining - 1);
        if (left < 0 || left >= remaining) return false;
        bool change = RedirectPolicy.ChangeToGet(code, post, getOrHead);
        if (code == 307 || code == 308) return !change;
        if (code == 303) return change == !getOrHead;
        return code >= 300 && code <= 302 && change == post;
    }

    [Prove, NoAlloc]
    static bool RequestDeadlineShrinks(int timeout, long first, long next)
    {
        Prove.Assume(timeout > 0 && first >= 0 && next >= first);
        int before = HttpTimeout.RemainingMilliseconds(timeout, first);
        int after = HttpTimeout.RemainingMilliseconds(timeout, next);
        return after >= 0 && after <= before && before <= timeout &&
            (after == 0 ? next >= timeout : checked(next + after) == timeout);
    }

    [Prove, NoAlloc]
    static bool BufferedRequestFits(int used, int start, int length)
    {
        Prove.Assume(start >= 0 && used >= start && length >= 0);
        int count = RequestLimits.BufferedBody(used, start, length);
        int end = checked(start + count);
        return count >= 0 && end <= used && count <= length &&
            (end == used || count == length);
    }

    // Demonstrate why comparing after an unchecked multiply is too late.
    [ProveFails("returns false")]
    static bool RequestLengthUnchecked(int prefix, int digit, int limit)
    {
        Prove.Assume(prefix >= 0 && (uint)digit < 10 && limit >= 0);
        int length = unchecked(prefix * 10 + digit);
        return length < 0 || length > limit || (long)prefix * 10 + digit <= limit;
    }

    [Prove, NoAlloc]
    static bool PipePublicationFits(int used, int count, int capacity)
    {
        Prove.Assume(used >= 0 && used <= capacity);
        int end = PipeBounds.WrittenEnd(used, count, capacity);
        if (end < 0) return count < 0 || (long)used + count > capacity;
        return end == checked(used + count) && end >= used && end <= capacity;
    }

    [Prove, NoAlloc]
    static bool PipeRetainedBytes(long consumed, long examined, long previous, long snapshot, long published)
    {
        Prove.Assume(previous >= 0 && previous <= snapshot && snapshot <= published);
        if (!PipeBounds.ValidAdvance(consumed, examined, previous, snapshot)) return true;
        long retained = checked(published - consumed);
        long seen = checked(examined - consumed);
        return retained >= seen && seen >= 0 && retained <= published &&
            checked(retained - seen) <= checked(published - previous) &&
            checked(retained - seen) >= checked(published - snapshot);
    }

    [Prove, NoAlloc]
    static bool PipeSegmentRecycling(int owners, bool tail, int start, int end, long take)
    {
        Prove.Assume((uint)owners <= 3 && start >= 0 && start <= end && take >= 0);
        if (!PipeBounds.CanRecycle(owners, tail, start, end, take)) return true;
        long left = checked(take - (end - start));
        return left >= 0 && left <= take && (owners & PipeBounds.Reader) == 0 &&
            (!tail || (owners & PipeBounds.Writer) == 0);
    }

    [Prove, NoAlloc]
    static bool PipeOwnership(int owners, int length)
    {
        Prove.Assume((uint)owners <= 3 && length >= 0);
        int writing = PipeBounds.Lease(owners, PipeBounds.Writer, true);
        int both = PipeBounds.Lease(writing, PipeBounds.Reader, true);
        int tail = PipeBounds.Lease(both, PipeBounds.Reader, false);
        int free = PipeBounds.Lease(tail, PipeBounds.Writer, false);
        return !PipeBounds.CanRecycle(both, false, 0, length, length) &&
            !PipeBounds.CanRecycle(tail, true, 0, length, length) &&
            PipeBounds.CanRecycle(free, true, 0, length, length);
    }

    // A small destination may split the body again. The unread suffix
    // beyond Content-Length must survive both advances in its entirety.
    [Prove, NoAlloc]
    static bool RequestBoundary(int available, int remaining, int capacity)
    {
        Prove.Assume(available >= 0 && remaining >= 0 && capacity >= 0);
        int first = RequestLimits.BufferedBody(available, 0, remaining < capacity ? remaining : capacity);
        int rest = RequestLimits.BufferedBody(checked(available - first), 0, checked(remaining - first));
        int consumed = checked(first + rest);
        return first <= capacity && consumed == (available < remaining ? available : remaining) &&
            checked(available - consumed) == (available > remaining ? available - remaining : 0);
    }

    // The server emits low nibbles. The client's checked decoder can
    // reconstruct each step exactly, including the zero terminator.
    [Prove, NoAlloc]
    static bool ChunkRoundTrip(int size, int room)
    {
        Prove.Assume(size >= 0 && room >= 0);
        int digit = RequestLimits.ChunkDigit(size);
        int decoded = ChunkSize.AppendChunkDigit(size >> 4, digit, room);
        return decoded == (size <= room ? size : -1) && (size == 0 || (size >> 4) < size);
    }

    // A data read can require a separator but cannot finish the message.
    // Only parsing the terminal chunk and trailers may do that.
    [Prove, NoAlloc]
    static bool ChunkProgress(int pending, int count)
    {
        Prove.Assume(pending > 0 && count > 0 && count <= pending);
        int next = ChunkSize.AfterRead(pending, count);
        return next != ChunkSize.Done && next != ChunkSize.NeedSize &&
            (count == pending ? next == ChunkSize.NeedSeparator :
                next > 0 && next < pending && checked(next + count) == pending);
    }

    [Prove, NoAlloc]
    static bool ChunkBudget(int limit, int first, int second)
    {
        Prove.Assume(limit >= 0 && first >= 0 && second >= 0);
        int left = ChunkSize.Reserve(limit, first);
        if (left < 0) return first > limit;
        int rest = ChunkSize.Reserve(left, second);
        if (rest < 0) return (long)first + second > limit;
        return rest >= 0 && rest <= left && checked(first + second + rest) == limit;
    }

    // A block can span chunks. Reserving the next size must leave room
    // for the whole block without overflowing the cumulative byte count.
    [Prove, NoAlloc]
    static bool ChunkBlockBounds(int limit, int used, int pending, int count, int previous)
    {
        Prove.Assume(used >= 0 && used < limit && pending > 0);
        int budget = ChunkSize.Reserve(checked(limit - used), pending);
        if (budget < 0) return (long)used + pending > limit;
        int room = ChunkSize.BlockCapacity(pending, budget, previous);
        Prove.Assume(count > 0 && count <= room && count <= pending);
        int next = checked(used + count);
        return room <= 4096 && checked(used + room) <= limit &&
            (room == 4096 || used + room == limit ||
                (room == pending && (previous == 0 || previous == 4096))) &&
            next > used && checked(next + (pending - count) + budget) == limit;
    }

    [Prove, NoAlloc]
    static bool ChunkReuse(bool persistent, bool stopped, int pending, int count)
    {
        Prove.Assume(pending > 0 && count > 0 && count <= pending);
        int next = ChunkSize.AfterRead(pending, count);
        return !RequestLimits.CanReuse(persistent, stopped, next == ChunkSize.Done) &&
            RequestLimits.CanReuse(persistent, stopped, true) == (persistent && !stopped);
    }

    // A later observation cannot revive an expired connection. Near
    // long.MaxValue no start + duration calculation is needed.
    [Prove, NoAlloc]
    static bool PoolExpiration(long created, long first, long second, long timeout)
    {
        Prove.Assume(created >= 0 && created <= first && first <= second);
        bool before = PoolBounds.Expired(created, first, timeout);
        bool after = PoolBounds.Expired(created, second, timeout);
        return (!before || after) && (timeout >= 0 || !after) &&
            (timeout != 0 || before) && (!after || checked(second - created) >= timeout);
    }

    [Prove, NoAlloc]
    static bool PoolEligibility(bool keep, bool noBody, bool length, bool chunks, bool clean)
    {
        bool reuse = PoolBounds.Reusable(keep, noBody, length, chunks, clean);
        if (!keep || !clean || (length && chunks)) return !reuse;
        return reuse == (noBody || length != chunks);
    }

    // Returning a reusable connection to a full pool evicts exactly one
    // entry. A rejected connection cannot displace an existing one.
    [Prove, NoAlloc]
    static bool PoolAccounting(int idle, int capacity, bool drop)
    {
        Prove.Assume(capacity > 0 && idle >= 0 && idle <= capacity);
        int after = PoolBounds.AfterReturn(idle, capacity, drop);
        if (drop) return after == idle;
        int slot = idle == capacity ? checked(idle - 1) : idle;
        return slot >= 0 && slot < capacity && after == checked(slot + 1) && after <= capacity;
    }

    // The lock serializes the two claim attempts. Whichever goes first
    // owns delivery until the waiting thread releases the slot.
    [Prove, NoAlloc]
    static bool PipeSingleDelivery(int state, bool first, bool second)
    {
        Prove.Assume((uint)state <= PipeBounds.Canceled);
        int winner = PipeBounds.Claim(state, first);
        int after = PipeBounds.Claim(winner, second);
        return after == winner && (state == PipeBounds.Waiting
            ? winner == (first ? PipeBounds.Canceled : PipeBounds.Ready)
            : winner == state);
    }

    [Prove, NoAlloc]
    static bool PipeBackpressure(long published, long examined, long pause, long resume,
        bool canceled, bool done)
    {
        Prove.Assume(published >= 0 && examined >= 0 && examined <= published);
        Prove.Assume(pause >= 0 && resume >= 0 && resume <= pause);
        bool wait = PipeBounds.Pause(published, pause, canceled, done);
        long left = checked(published - examined);
        bool wake = PipeBounds.Resume(left, resume);
        return (!wait || (!canceled && !done && pause > 0 && published >= pause &&
            !PipeBounds.Resume(published, resume))) &&
            (left != 0 || wake) && (!wake || !PipeBounds.Pause(left, pause, false, false));
    }
}

static class DatabaseSpecs
{
    [Prove]
    static bool DatabaseTerminatorFits(int bytes)
    {
        Prove.Assume(bytes >= 0);
        int size = System.Data.DatabaseBounds.BufferSize(bytes);
        if (size < 0) return bytes == int.MaxValue;
        return checked(bytes + 1) == size && bytes < size;
    }

    [Prove]
    static bool DatabaseColumnFits(int ordinal, int count)
    {
        Prove.Assume(count >= 0);
        if (!System.Data.DatabaseBounds.ValidColumn(ordinal, count))
            return ordinal < 0 || ordinal >= count;
        return checked(ordinal + 1) <= count && ordinal >= 0;
    }

    [Prove]
    static bool DatabaseIsolation(int raw)
    {
        var level = (IsolationLevel)raw;
        bool standard = level == IsolationLevel.ReadUncommitted ||
            level == IsolationLevel.ReadCommitted || level == IsolationLevel.RepeatableRead ||
            level == IsolationLevel.Serializable;
        var sqlite = Microsoft.Data.Sqlite.SqliteIsolation.Effective(level);
        var pg = Npgsql.PgIsolation.Effective(level);
        if (level == IsolationLevel.Unspecified)
            return sqlite == IsolationLevel.Serializable && pg == IsolationLevel.ReadCommitted;
        if (standard) return sqlite == IsolationLevel.Serializable && pg == level;
        return sqlite == IsolationLevel.Chaos &&
            pg == (level == IsolationLevel.Snapshot ? level : IsolationLevel.Chaos);
    }
}
