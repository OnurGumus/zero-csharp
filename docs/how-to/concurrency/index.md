---
title: Concurrency
index: 6
---

# Concurrency

Two customers are waiting for replies. Serving both faster depends on
what the program is doing while they wait.

| Where does the time go? | What can help? |
|---|---|
| Waiting for two independent network replies | [Start both requests before awaiting the results](use-async-and-await.html) so the waits can overlap. |
| Waiting inside a loop that reads one connection | [Give each connection a fiber](use-fibers.html). The loop can pause on a read while another loop gets a turn. |
| Calculating every pixel in a large image | [Split a loop across processors](run-in-parallel.html). Each worker can calculate different pixels at the same time. |

Suppose the first request takes 30 milliseconds. If it yields the thread
while waiting for a reply, the thread can send the second request right
away. If it spends all 30 milliseconds doing arithmetic on that thread,
the second request has to wait.

The same question matters for [database calls](../libraries/databases.html#async-methods).
PostgreSQL lets other work run while it waits for the server. A SQLite
call can block the thread even when the method name ends in `Async`.
