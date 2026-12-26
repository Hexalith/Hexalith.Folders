> test info



test suite: `nbomber_default_test_suite_name`

test name: `nbomber_default_test_name`

session id: `2026-12-26_07-02-39_b1bbfa8a`

> scenario stats



scenario: `folder_workspace_full_lifecycle`

  - duration: `00:00:09`

load simulations:

  - `inject`, rate: `2`, interval: `00:00:01`, during: `00:00:09`

|scenario and steps|ok stats|
|---|---|
|scenario name|`folder_workspace_full_lifecycle`|
|requests|total = `90`, ok = `90`, fail = `0`|
|RPS (req/sec)|total = `10`/s, ok = `10`/s, fail = `0`/s|
|latency (ms)|min = `0.02`, mean = `0.62`, max = `15.21`, StdDev = `2.32`|
|latency percentile (ms)|p50 = `0.1`, p75 = `0.19`, p95 = `2.35`, p99 = `14.49`|
|||
|step name|`prepare_workspace`|
|requests|total = `18`, ok = `18`, fail = `0`|
|RPS (req/sec)|total = `2`/s, ok = `2`/s, fail = `0`/s|
|latency (ms)|min = `0.09`, mean = `0.99`, max = `14.49`, StdDev = `3.28`|
|latency percentile (ms)|p50 = `0.13`, p75 = `0.28`, p95 = `0.6`, p99 = `14.49`|
|||
|step name|`acquire_workspace_lock`|
|requests|total = `18`, ok = `18`, fail = `0`|
|RPS (req/sec)|total = `2`/s, ok = `2`/s, fail = `0`/s|
|latency (ms)|min = `0.03`, mean = `0.21`, max = `2.35`, StdDev = `0.52`|
|latency percentile (ms)|p50 = `0.06`, p75 = `0.14`, p95 = `0.36`, p99 = `2.35`|
|||
|step name|`mutate_workspace_file`|
|requests|total = `18`, ok = `18`, fail = `0`|
|RPS (req/sec)|total = `2`/s, ok = `2`/s, fail = `0`/s|
|latency (ms)|min = `0.13`, mean = `1.09`, max = `15.21`, StdDev = `3.43`|
|latency percentile (ms)|p50 = `0.19`, p75 = `0.4`, p95 = `0.72`, p99 = `15.21`|
|||
|step name|`commit_workspace`|
|requests|total = `18`, ok = `18`, fail = `0`|
|RPS (req/sec)|total = `2`/s, ok = `2`/s, fail = `0`/s|
|latency (ms)|min = `0.06`, mean = `0.51`, max = `6.94`, StdDev = `1.56`|
|latency percentile (ms)|p50 = `0.08`, p75 = `0.14`, p95 = `0.5`, p99 = `6.94`|
|||
|step name|`read_workspace_status`|
|requests|total = `18`, ok = `18`, fail = `0`|
|RPS (req/sec)|total = `2`/s, ok = `2`/s, fail = `0`/s|
|latency (ms)|min = `0.02`, mean = `0.28`, max = `4.45`, StdDev = `1.01`|
|latency percentile (ms)|p50 = `0.03`, p75 = `0.05`, p95 = `0.1`, p99 = `4.45`|


> status codes for scenario: `folder_workspace_full_lifecycle`



|status code|count|message|
|---|---|---|
|Accepted|72||
|Allowed|18||


