# 4. Retry in place, then dead-letter

**Status:** accepted

## Context
Some failures pass by themselves (the database is briefly unavailable). Others never will (an invalid message). One bad
message must not stop the stream, and no message may be lost.

## Decision
- **Invalid or unreadable message:** straight to the dead-letter topic.
- **Anything else:** retry on the spot, 5 attempts by default, waiting longer each time with some randomness, then
  dead-letter it with the reason.
- **Dead-letter publish fails:** go back to the same message and try again. Carrying on would lose it, because
  committing a later offset also marks every earlier message in the partition as done.

Startup fails if the waiting time could use more than half of Kafka's `max.poll.interval.ms`, the limit after which
Kafka assumes the consumer has died.

## Alternatives rejected
- **Retry topics.** A failed message moves to a "try later" topic, so others do not wait. But it also changes the order
  of events within an account, and the rules depend on that account's recent history.
- **Retry forever.** One bad message would block its partition for good.
- **Dead-letter on the first failure.** A short database restart would fill the dead-letter topic with good messages.

## Consequences
- Order within an account is kept, except for messages that end up dead-lettered.
- While one message is retried, later messages in all partitions of that worker wait.
- An outage longer than the retry time sends valid messages to the dead-letter topic. They are marked `Transient` so
  they can be found and replayed; the replay tool does not exist yet.
- If the dead-letter topic itself is unavailable, the worker stops making progress on purpose, and consumer lag grows.
