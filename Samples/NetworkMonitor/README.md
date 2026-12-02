# Network Monitor samples

1. In **Network Monitor**, add a device named **This PC** with host `127.0.0.1`, group `Lab`, and role `Workstation`. Leave the TCP port blank to monitor ICMP. Start monitoring to collect the first sample.
2. Add a second device for a service you manage. Enter its host and its single TCP port, give it the `Lab` group, and assign an upstream parent if appropriate. Use **Poll now** to see its latest result and select it to inspect history.
3. Pause `Lab`, or schedule a maintenance window for the group. Compare the status with the retained history and export the measurements to CSV.
4. To see the optional Syslog intake format, review [the sample datagrams](01-Syslog-Datagrams.txt). The local listener is available after monitoring starts. Send one complete datagram per line from a system you manage to the address and port configured in Briareus.
