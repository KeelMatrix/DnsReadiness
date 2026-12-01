# Security Policy

## Reporting a Vulnerability

Send a private report to keelmatrix@gmail.com or use the repository's private vulnerability reporting feature when available. Keep security details out of public issues. Include the package version, runtime, operating system, expected and observed behavior, and an example using synthetic DNS data.

## Supported Versions

Security fixes are prioritized for the latest released line.

## DNS trust and destinations

Select one trusted numeric bootstrap resolver in host configuration. DNS-derived addresses must pass policy before direct queries begin. A prohibited address in an accepted A or AAAA answer stops discovery before another lookup or any direct send in that discovery attempt. The blocked endpoint is retained as unattempted. Direct queries always use port 53. This profile denies the following IPv4 prefixes.

```text
0.0.0.0/8       10.0.0.0/8       100.64.0.0/10     127.0.0.0/8
169.254.0.0/16  172.16.0.0/12    192.0.0.0/24      192.0.2.0/24
192.88.99.0/24  192.168.0.0/16   198.18.0.0/15     198.51.100.0/24
203.0.113.0/24  224.0.0.0/4      240.0.0.0/4
```

IPv6 permits `2000::/3` except `2001::/23`, `2001:db8::/32`, `2002::/16` and `3fff::/20`. Mapped IPv4 is evaluated as IPv4. An explicitly configured exact-address exception admits traffic to that address, including private and loopback routes. Unspecified addresses, multicast, scoped IPv6 and limited broadcast are always rejected. Keep exception lists in trusted configuration.

Use network-level egress restrictions and limit concurrent operations in applications that accept untrusted input. Four concurrent queries is a per-operation limit. The bootstrap view can differ from the parent delegation and a certificate authority's view.
