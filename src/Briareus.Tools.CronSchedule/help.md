# Cron Schedule

Cron Schedule builds five-field Unix cron expressions and explains existing ones in plain English. It follows the syntax used by Unix and Cronie schedulers.

## When to use it

- Write a schedule for a cron job, a CI pipeline, or a scheduled task that uses cron syntax.
- Find out what an expression you inherited does.
- Find which field of an expression is wrong.

## Quick start

1. On **Build schedule**, choose a **Schedule preset**, such as **Weekdays at 09:00**.
2. Change any of the five fields if you need to.
3. Select **Copy expression**.

To read an existing schedule, open **Explain cron**, paste the expression, and read the **English explanation**.

## The five fields

An expression is five values separated by spaces, in this order.

| Field | Accepts |
| --- | --- |
| **Minute** | `0` to `59` |
| **Hour** | `0` to `23`, in 24-hour time |
| **Day of month** | `1` to `31` |
| **Month** | `1` to `12`, or `Jan` to `Dec` |
| **Day of week** | `0` to `7`, or `Sun` to `Sat`. Both `0` and `7` mean Sunday |

## What you can write in a field

| Write | Meaning | Example |
| --- | --- | --- |
| `*` | Every value | `*` in **Hour** means every hour |
| A list with commas | Each listed value | `1,15` in **Day of month** |
| A range with a dash | Every value from the first to the last | `mon-fri` in **Day of week** |
| A step with a slash | Every so many values | `*/15` in **Minute** means every 15 minutes |

## Presets

| Preset | Expression |
| --- | --- |
| Every 15 minutes | `*/15 * * * *` |
| Hourly on the hour | `0 * * * *` |
| Daily at 09:00 | `0 9 * * *` |
| Weekdays at 09:00 | `0 9 * * mon-fri` |
| Mondays at 09:00 | `0 9 * * mon` |
| Weekends at 09:00 | `0 9 * * sun,sat` |
| First of the month at 09:00 | `0 9 1 * *` |
| January 1 at midnight | `0 0 1 jan *` |

## Explain an expression

1. Open **Explain cron**.
2. Paste one expression into **Cron expression**. A shortcut also works: `@hourly`, `@daily`, `@weekly`, `@monthly`, `@yearly`, or `@reboot`.
3. Read the **English explanation**. If the expression is not valid, the message names the field to correct.

**Explain this schedule** on the build tab sends the generated expression straight to this tab.

## Limits

| Item | Limit |
| --- | --- |
| Fields | Exactly five. Expressions with a seconds or year field are not supported |
| Expression length | 1,024 characters |

## Privacy and safety

Cron Schedule only reads and writes expressions. It does not create or run scheduled jobs.

> The time zone is decided by the scheduler that runs the job, not by Briareus. Check the time zone of your server or service.

## Troubleshooting

| Problem | What to do |
| --- | --- |
| An expression from another product is rejected | It may have six or seven fields, or use symbols such as `?`, `L`, or `#`. Those belong to other cron dialects. Rewrite it with five fields |
| The job runs more often than expected | When both **Day of month** and **Day of week** are set, Unix cron runs the job when either one matches. The explanation says so |
| A field is reported as invalid | Check its range in the table above, and remove spaces inside the field |
