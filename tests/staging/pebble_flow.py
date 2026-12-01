"""Exercise an installed package against a disposable loopback DNS zone and Pebble."""
import argparse
import datetime as dt
import ipaddress
import json
import os
from pathlib import Path
import socket
import subprocess
import tempfile
import time

from acme import challenges, client, messages
from cryptography import x509
from cryptography.hazmat.primitives import hashes, serialization
from cryptography.hazmat.primitives.asymmetric import rsa
from cryptography.x509.oid import NameOID
from dnslib import A, NS, QTYPE, RR, SOA, TXT
from dnslib.server import DNSLogger, DNSServer
from josepy import JWKRSA
import requests


class Zone:
    name = "readiness.test."
    server = "ns.readiness.test."
    owner = "_acme-challenge.readiness.test."

    def __init__(self):
        self.value = None

    def resolve(self, request, handler):
        reply = request.reply(aa=1, ra=1)
        name = str(request.q.qname).lower()
        kind = QTYPE[request.q.qtype]
        value = None
        if kind == "SOA" and name == self.name:
            value = SOA(self.server, "hostmaster.readiness.test.", (1, 30, 30, 60, 0))
        elif kind == "NS" and name == self.name:
            value = NS(self.server)
        elif kind == "A" and name == self.server:
            value = A("127.0.0.1")
        elif kind == "TXT" and name == self.owner and self.value is not None:
            value = TXT(self.value)
        if value is not None:
            reply.add_answer(RR(name, request.q.qtype, ttl=0, rdata=value))
        return reply


def issue_tls_identity(directory):
    key = rsa.generate_private_key(public_exponent=65537, key_size=2048)
    subject = x509.Name([x509.NameAttribute(NameOID.COMMON_NAME, "localhost")])
    now = dt.datetime.now(dt.timezone.utc)
    cert = (x509.CertificateBuilder().subject_name(subject).issuer_name(subject)
            .public_key(key.public_key()).serial_number(x509.random_serial_number())
            .not_valid_before(now - dt.timedelta(minutes=1)).not_valid_after(now + dt.timedelta(hours=1))
            .add_extension(x509.SubjectAlternativeName([x509.DNSName("localhost"),
                           x509.IPAddress(ipaddress.ip_address("127.0.0.1"))]), critical=False)
            .add_extension(x509.BasicConstraints(ca=True, path_length=None), critical=True)
            .sign(key, hashes.SHA256()))
    cert_path, key_path = directory / "tls.pem", directory / "tls-key.pem"
    cert_path.write_bytes(cert.public_bytes(serialization.Encoding.PEM))
    key_path.write_bytes(key.private_bytes(serialization.Encoding.PEM, serialization.PrivateFormat.PKCS8,
                                           serialization.NoEncryption()))
    return cert_path, key_path


def port():
    with socket.socket() as sock:
        sock.bind(("127.0.0.1", 0))
        return sock.getsockname()[1]


def exercise(pebble, consumer, runtimeconfig, directory):
    zone = Zone()
    logger = DNSLogger("error", prefix=False)
    dns = DNSServer(zone, address="127.0.0.1", port=53, logger=logger)
    dns_tcp = DNSServer(zone, address="127.0.0.1", port=53, tcp=True, logger=logger)
    cert, key = issue_tls_identity(directory)
    listen, management = port(), port()
    while management == listen:
        management = port()
    url = f"https://127.0.0.1:{listen}/dir"
    config = {"pebble": {"listenAddress": f"127.0.0.1:{listen}",
                         "managementListenAddress": f"127.0.0.1:{management}",
                         "certificate": str(cert), "privateKey": str(key),
                         "httpPort": 5002, "tlsPort": 5001}}
    config_path = directory / "config.json"
    config_path.write_text(json.dumps(config), encoding="utf-8")
    dns.start_thread()
    dns_tcp.start_thread()
    try:
        with (directory / "pebble.log").open("w", encoding="utf-8") as log:
            process = subprocess.Popen([pebble, "-config", str(config_path), "-dnsserver", "127.0.0.1:53"],
                                       stdout=log, stderr=subprocess.STDOUT,
                                       env=dict(os.environ, PEBBLE_VA_NOSLEEP="1", PEBBLE_WFE_NONCEREJECT="0",
                                                PEBBLE_VA_ALWAYS_VALID="0", PEBBLE_AUTHZREUSE="0"))
            try:
                for _ in range(100):
                    if process.poll() is not None:
                        raise RuntimeError("Pebble stopped at startup")
                    try:
                        requests.get(url, verify=str(cert), timeout=1).raise_for_status()
                        break
                    except requests.ConnectionError:
                        time.sleep(.1)
                os.environ["REQUESTS_CA_BUNDLE"] = str(cert)
                account_key = JWKRSA(key=rsa.generate_private_key(public_exponent=65537, key_size=2048))
                net = client.ClientNetwork(account_key, timeout=5)
                acme = client.ClientV2(client.ClientV2.get_directory(url, net), net)
                acme.new_account(messages.NewRegistration.from_data(terms_of_service_agreed=True))
                csr = (x509.CertificateSigningRequestBuilder()
                       .subject_name(x509.Name([x509.NameAttribute(NameOID.COMMON_NAME, zone.name[:-1])]))
                       .add_extension(x509.SubjectAlternativeName([x509.DNSName(zone.name[:-1])]), critical=False)
                       .sign(rsa.generate_private_key(public_exponent=65537, key_size=2048), hashes.SHA256()))
                order = acme.new_order(csr.public_bytes(serialization.Encoding.PEM))
                challenge = next(c for c in order.authorizations[0].body.challenges if isinstance(c.chall, challenges.DNS01))
                value = challenge.chall.validation(account_key)
                cmd = ["dotnet", "exec", "--runtimeconfig", str(runtimeconfig), str(consumer), zone.owner, value]
                env = dict(os.environ, KEELMATRIX_NO_TELEMETRY="1", DOTNET_CLI_TELEMETRY_OPTOUT="1")
                for expected in ["TimedOut", "Ready"]:
                    if expected == "Ready":
                        zone.value = value
                    subprocess.run(cmd + [expected], check=True, timeout=10, env=env)
                acme.answer_challenge(challenge, challenge.chall.response(account_key))
                verified = acme.poll_authorizations(order, dt.datetime.now() + dt.timedelta(seconds=30))
                assert all(a.body.status == messages.STATUS_VALID for a in verified.authorizations)
                print("Pebble validated the published DNS-01 challenge.")
            finally:
                process.terminate()
                process.wait(timeout=10)
    finally:
        dns_tcp.stop()
        dns_tcp.server.server_close()
        dns.stop()
        dns.server.server_close()


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("pebble", type=Path)
    parser.add_argument("consumer", type=Path)
    parser.add_argument("runtimeconfig", type=Path)
    args = parser.parse_args()
    with tempfile.TemporaryDirectory() as tmp:
        exercise(args.pebble.resolve(), args.consumer.resolve(), args.runtimeconfig.resolve(), Path(tmp))
