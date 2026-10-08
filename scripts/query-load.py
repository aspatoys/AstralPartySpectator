"""Bounded one-request-per-second spectator query probe; never prints snapshot data."""
import argparse
import concurrent.futures
import json
import time
import urllib.error
import urllib.parse
import urllib.request


def query(url, code, number, started):
    target = url.rstrip('/') + '/query?id=' + urllib.parse.quote(code, safe='')
    request = urllib.request.Request(target, headers={'Accept': 'application/json'})
    try:
        with urllib.request.urlopen(request, timeout=45) as response:
            status, body = response.status, response.read(2_000_000)
    except urllib.error.HTTPError as error:
        status, body = error.code, error.read(2_000_000)
    except Exception as error:
        return number, started, round(time.monotonic() - started, 3), 'network_error', type(error).__name__
    try:
        payload = json.loads(body)
        category = payload.get('error', payload.get('status', 'ok'))
    except (ValueError, AttributeError):
        category = 'non_json'
    return number, started, round(time.monotonic() - started, 3), status, category


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--url', required=True)
    parser.add_argument('--code', required=True)
    parser.add_argument('--count', type=int, default=12)
    args = parser.parse_args()
    if not 1 <= args.count <= 30:
        parser.error('--count must be between 1 and 30')
    # Space actual submission times, even when an earlier timer fires late.
    interval = 1.05
    futures = []
    next_at = time.monotonic()
    with concurrent.futures.ThreadPoolExecutor(max_workers=args.count) as pool:
        for index in range(args.count):
            delay = next_at - time.monotonic()
            if delay > 0:
                time.sleep(delay)
            launched = time.monotonic()
            futures.append(pool.submit(query, args.url, args.code, index + 1, launched))
            next_at = launched + interval
        results = sorted((future.result() for future in futures), key=lambda row: row[0])
    for number, _, elapsed, status, category in results:
        print(f'{number:02d} status={status} seconds={elapsed:.3f} result={category}')
    gaps = [b[1] - a[1] for a, b in zip(results, results[1:])]
    counts = {str(status): sum(row[3] == status for row in results) for status in set(row[3] for row in results)}
    print(f'count={len(results)} min_start_gap={min(gaps):.3f}s' if gaps else f'count={len(results)}')
    print('statuses=' + json.dumps(counts, ensure_ascii=False, sort_keys=True))


if __name__ == '__main__':
    main()
