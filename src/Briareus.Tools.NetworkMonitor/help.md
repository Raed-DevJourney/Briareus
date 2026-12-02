# Network Monitor

The Network Monitor checks, at a regular interval, whether the devices you register can be reached, how quickly they answer, and whether a service port on them is open. It keeps a history, raises alerts, and shows the traffic of your own computer's network adapters.

## When to use it

- Keep an eye on a router, a server, or a printer on your network.
- Find out when a device went down and for how long.
- See whether slow responses come from one device or from something upstream of it.
- Collect Syslog messages from your devices in one list.

## Quick start

1. On the **Devices** tab, select **Add device**.
2. Enter a **Device name** and its **Hostname or IP**. Add a **TCP port** if you also want to check a service.
3. Select **Save device**.
4. Select **Start monitoring**.

The tiles at the top count the devices that are **Up**, **Degraded**, **Down**, and **Paused**, and the **Alerts to review**.

## Register devices

| Field | Purpose |
| --- | --- |
| **Device name** | The name shown in lists and alerts |
| **Hostname or IP** | The address to check |
| **TCP port** | Optional. A port from 1 to 65535 to test, in addition to the ping |
| **Group** | Optional. Lets you pause several devices or put them in maintenance together |
| **Role** | Optional. A description such as Router or Server |
| **Upstream device** | Optional. The device this one depends on, such as the switch it is plugged into |

- **Edit device** changes the selected device, and **Remove** deletes it.
- **Pause device** and **Pause group** stop checking a device or its whole group until you resume.

The device list shows each device's health, latency, upstream device, and its uptime over the last 30 days.

## Monitor

- **Start monitoring** begins the checks. Select it again to pause them.
- **Poll now** checks every enabled device at once, without waiting for the next interval.
- **Export CSV** saves the availability and history of your devices.

Each check sends a ping and, if you set a port, opens a TCP connection to it.

## History and topology

- **History**: choose a device to see a chart of its recent ping latency and a table of its recent checks. A gap in the chart is a failed ping.
- **Topology**: shows devices arranged under the devices they depend on. Use the arrow keys to expand and select. **View history** opens the selected device's history.

## Interfaces

**Interfaces** lists the network adapters of this computer with their state, incoming and outgoing rate, link speed, usage, errors, and discards. Readings begin when monitoring starts. **Pause interface** stops tracking the selected adapter.

## Alerts

An alert is raised when a device is down or slow for several checks in a row, so a single lost ping does not raise one.

- **Alerts** lists current and resolved alerts with their severity, start time, and resolution time.
- **Acknowledge** marks the selected alert as seen. Its history is kept.

## Settings and maintenance windows

On the **Maintenance** tab:

### Polling and alerts

| Setting | Meaning |
| --- | --- |
| **Interval (s)** | Seconds between rounds of checks |
| **Warning (ms)** | Response time that counts as a warning |
| **Critical (ms)** | Response time that counts as critical |
| **Checks to alert** | How many affected checks in a row raise an alert |

Select **Apply settings** to save them.

### Maintenance windows

A maintenance window suppresses alerts during planned work.

1. Enter a **Name**, and a **Group** to limit the window to one group. Leave **Group** empty to cover every device.
2. Enter **Starts** and **Ends** as `yyyy-MM-dd HH:mm`, in your computer's local time.
3. Tick **Repeat daily** to repeat the window at the same times each day.
4. Tick **Pause polling** to stop the checks as well as the alerts.
5. Select **Add window**.

## Discover devices

On the **Neighbors** tab, select **Read neighbor cache** to list the addresses and hardware addresses that Windows has already seen on your network. Select one and choose **Use selected address** to start a new device with it.

This reads what Windows already knows. It does not scan the network.

## Events and Syslog

**Events** lists what the monitor did and, optionally, Syslog messages from your devices.

1. Enter the **Bind IP** and **UDP port** to listen on. The defaults are `127.0.0.1` and `5514`.
2. Select **Start Syslog**.

Messages are accepted only from this computer and from the IP addresses of registered devices.

## Limits

| Item | Limit |
| --- | --- |
| Devices | 64 |
| Maintenance windows | 256 |
| Syslog message | 4,096 bytes |
| Neighbor entries listed | 512 |

## Privacy and safety

- The monitor contacts only the devices you register. Monitor only networks and devices you are responsible for.
- Your device list, settings, alerts, and history are saved on this computer, under `%LOCALAPPDATA%\Briareus\NetworkMonitor`, and are loaded the next time you open the tool.
- Monitoring runs only while Briareus is open and monitoring is started.
- The Syslog listener is off until you start it. To receive messages from other devices, bind it to an address of this computer that they can reach, and allow the port through Windows Firewall.

## Troubleshooting

| Problem | What to do |
| --- | --- |
| A device shows **Down** although it works | It may not answer pings. Many devices and firewalls block them. Add a **TCP port** that the device serves |
| Every device shows **Down** | Check this computer's own connection on the **Interfaces** tab |
| No alert was raised for a short outage | The outage was shorter than **Checks to alert** rounds. Lower that number |
| Too many alerts during planned work | Add a maintenance window that covers it |
| No Syslog messages arrive | Register the sending device's IP address, bind to an address the device can reach instead of `127.0.0.1`, and check the firewall |
| **Neighbors** is empty or short | Windows lists only addresses this computer has communicated with recently |
