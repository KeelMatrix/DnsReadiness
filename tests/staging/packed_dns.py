"""Exercise the installed Observe sample and both package assets against loopback DNS."""
import argparse
from contextlib import contextmanager
import os
from pathlib import Path
import socket
import subprocess
from threading import Event, Thread

from dnslib import A, DNSRecord, NS, QTYPE, RR, SOA, TXT

OWNER = "_acme-challenge.dns-01.test."
ZONE = "dns-01.test."
SERVER = "ns-1." + ZONE
VALUE = "A" * 43


@contextmanager
def peer(address, port, addresses, close_after_discovery=False):
    with socket.socket(socket.AF_INET, socket.SOCK_DGRAM) as sock:
        sock.bind((address, port))
        endpoint = sock.getsockname()
        sock.settimeout(.1)
        stop = Event()
        errors = []

        def answer():
            try:
                while not stop.is_set():
                    try:
                        data, sender = sock.recvfrom(65535)
                    except socket.timeout:
                        continue
                    query = DNSRecord.parse(data)
                    reply = query.reply(aa=1)
                    name, kind = str(query.q.qname), QTYPE[query.q.qtype]
                    if (name, kind) == (ZONE, "SOA"):
                        records = [SOA(SERVER, "hostmaster." + ZONE, (1, 1, 1, 1, 1))]
                    elif (name, kind) == (ZONE, "NS"):
                        records = [NS(SERVER)]
                    elif (name, kind) == (SERVER, "A"):
                        records = [A(ip) for ip in addresses]
                    elif (name, kind) == (OWNER, "TXT"):
                        records = [TXT(VALUE)]
                    else:
                        records = []
                    for record in records:
                        reply.add_answer(RR(name, query.q.qtype, rdata=record))
                    sock.sendto(reply.pack(), sender)
                    if close_after_discovery and (name, kind) == (SERVER, "AAAA"):
                        sock.close()
                        break
            except Exception as error:
                errors.append(error)

        thread = Thread(target=answer)
        thread.start()
        try:
            yield endpoint[1]
        finally:
            stop.set()
            thread.join(2)
            if thread.is_alive() or errors:
                raise RuntimeError(f"DNS fixture failed: {errors}")


def unused_port(ip, port=0):
    with socket.socket(socket.AF_INET, socket.SOCK_DGRAM) as sock:
        sock.bind((ip, port))
        return sock.getsockname()[1]


def invoke(command, expected_exit, *markers, clean_sample=False):
    env = dict(os.environ, KEELMATRIX_NO_TELEMETRY="1", DOTNET_CLI_TELEMETRY_OPTOUT="1")
    if clean_sample:
        env.pop("KEELMATRIX_NO_TELEMETRY")
    result = subprocess.run(command, env=env, timeout=8, capture_output=True, text=True)
    output = result.stdout + result.stderr
    if result.returncode != expected_exit or any(marker not in output for marker in markers):
        raise RuntimeError(f"Expected exit {expected_exit} and {markers}, got {result.returncode}: {output}")
    print(output.strip())


def exercise(work):
    sample = ["dotnet", work / "Observe/bin/Release/net10.0/Observe.dll"]
    with peer("127.0.0.1", 53, []) as _, peer("127.0.0.1", 0, ["127.0.0.1"]) as bootstrap:
        args = ["127.0.0.1", str(bootstrap), OWNER, VALUE]
        invoke(sample + args, 1, "DestinationBlocked (DestinationPolicy)")
        invoke(sample + args + ["--allow-loopback-authority"], 0, "Ready (None)", clean_sample=True)
        invoke(sample + args[:2] + ["invalid", VALUE], 2, "challengeOwner")

    # Reserve and release the unavailable endpoint before each local run. Never use an external address.
    unused_port("127.0.0.2", 53)
    with peer("127.0.0.3", 53, []) as _:
        for asset in ["net10.0", "netstandard2.0"]:
            out = work / asset / "bin/Release" / asset
            for host in [10, 11]:
                print(f"{asset} / .NET {host}", flush=True)
                cmd = ["dotnet", "exec", "--runtimeconfig", out / f"host.net{host}.runtimeconfig.json",
                       out / "Consumer.dll", "--loopback-probe"]
                invoke(cmd + [str(unused_port("127.0.0.1"))], 0, "TimedOut DiscoveryUnavailable rounds=0")
                # After the first view, retries cannot complete discovery or replace the route evidence.
                with peer("127.0.0.1", 0, ["127.0.0.2"], close_after_discovery=True) as port:
                    invoke(cmd + [str(port)], 0, "TimedOut DiscoveryUnavailable rounds=1 queries=", "127.0.0.2 Unreachable")
                with peer("127.0.0.1", 0, ["127.0.0.2", "127.0.0.3"]) as port:
                    invoke(cmd + [str(port)], 0, "Ready None", "127.0.0.2 Unreachable", "127.0.0.3 Matched")
                with peer("127.0.0.1", 0, ["127.0.0.3"], close_after_discovery=True) as port:
                    invoke(cmd + [str(port)], 0, "TimedOut DiscoveryUnavailable rounds=1")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("consumer_work", type=Path)
    exercise(parser.parse_args().consumer_work.resolve())
