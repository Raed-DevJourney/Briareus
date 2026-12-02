# Cron Schedule samples

In **Build schedule**, pick **Weekdays at 09:00**. Change **Minute** to `30` and **Hour** to `14`. The tool generates `30 14 * * mon-fri`. Use **Copy expression** to reuse the schedule or **Explain this schedule** to read the matching times.

In **Explain cron**, paste a schedule or shortcut from the following table. The five positions are minute, hour, day of month, month, and day of week.

| Expression | Schedule |
| --- | --- |
| `0 9 * * *` | At 09:00 every day |
| `*/35 * * * *` | At minute 0 and 35 of each hour |
| `30 4 1,15 * fri` | At 04:30 on the 1st and 15th, and on Fridays |
| `0 9 */15 * mon` | At 09:00 on the 1st, 16th, or 31st when that date is also a Monday |
| `0 0 31 feb *` | Valid fields with no matching calendar date |
| `@reboot` | Once at startup |

The tool reads five-field Unix schedules and conventional `@` shortcuts. Your scheduler determines the time zone. [Cronie crontab reference](https://github.com/cronie-crond/cronie/blob/master/man/crontab.5)
