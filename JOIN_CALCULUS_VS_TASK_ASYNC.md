# Join Calculus in This Repository vs. C# `async`/`await`

## Scope

This report compares the implementation in this repository with the ordinary C# Task-based Asynchronous Pattern (TAP). It is not a comparison with an idealized or complete join-calculus runtime. That distinction matters: this code explicitly describes itself as incomplete, unoptimized, and unsuitable for production use ([README.md:17-22](README.md#L17-L22)).

The repository targets .NET Standard 2.0 for the library and .NET Framework 4.8 for its examples ([ZsK.Joins.csproj:3](code/ZsK.Joins/ZsK.Joins.csproj#L3), [Examples.csproj:3](code/Examples/Examples.csproj#L3)). The implementation nevertheless uses an older, delegate-heavy style and hand-managed threads, waits, and synchronization.

## Executive summary

**Join calculus and TAP solve overlapping concurrency problems, but they expose fundamentally different abstractions.**

- **This join-calculus library is a message-pattern coordination engine.** Developers declare named synchronous and asynchronous endpoints, combine them into *chords*, and specify that a body runs only after all messages required by the chord are present. The `&` operator builds a chord and the `*` operator repeats an endpoint within that chord ([MethodBase.cs:57-69](code/ZsK.Joins/Methods/MethodBase.cs#L57-L69)). Matching consumes queued messages atomically with respect to the `Joiner`'s main lock and collates their arguments for the body ([Joiner.cs:72-104](code/ZsK.Joins/Chords/Joiner.cs#L72-L104)).
- **TAP is an operation-completion model.** A method starts an operation and returns a `Task`, `Task<T>`, `ValueTask`, or `ValueTask<T>`. `await` asynchronously suspends the containing method until that operation completes, without blocking its thread. The Task carries the result and the operation's exceptional or canceled completion state.
- **This repository's `@async` is not C#'s `async`.** `@async` is an empty marker class ([Classes.cs:218](code/ZsK.Joins/Chords/Classes.cs#L218)); invoking an asynchronous method enqueues a message and returns `null` ([AsyncMethod.cs:70-80](code/ZsK.Joins/Methods/AsyncMethod.cs#L70-L80)). There is no awaitable object, continuation state, result, exception channel, or cancellation token.
- **The strongest native advantage of the join library is declarative, reusable, multi-message coordination.** An expression such as `wait & n*signal` says “consume one wait request and `n` earlier or future signals, then release the waiter,” while the same rule remains installed for later batches ([WaitForMany.cs:7-22](code/Examples/5_WaitForMany.cs#L7-L22)).
- **The strongest native advantages of TAP are asynchronous suspension and standard operation lifecycles.** It integrates with I/O, returns values, propagates exceptions and cancellation, captures UI or custom synchronization contexts, and composes operations with combinators such as `Task.WhenAll` and `Task.WhenAny`.
- **Neither is theoretically exclusive.** A general-purpose language can emulate both. TAP can implement a join rule with channels, locks, counters, barriers, or a coordinator state machine. A join runtime could, in principle, represent Task-like completion and result propagation with channels. But those emulations are materially less direct, and this particular repository cannot provide a complete TAP implementation without major additions.

## 1. The two models are about different objects

### Join calculus: messages and firing rules

In this implementation, `Joiner.NewSyncMethod(...)` and `Joiner.NewAsyncMethod(...)` create endpoint objects associated with signatures ([Joiner.cs:220-261](code/ZsK.Joins/Chords/Joiner.cs#L220-L261)). The endpoints are placed in queues. A chord is a persistent pattern over those queues; it fires when every endpoint has at least its declared multiplicity. The matching operation selects messages, removes them, and supplies their arguments to a body.

For example, the asynchronous buffer creates a synchronous `get` endpoint and asynchronous `put` endpoint, then installs one rule:

```csharp
get = joiner.NewSyncMethod<T>(Get);
put = joiner.NewAsyncMethod<T>(Put);

(get & put).Do((T t) => {
    return t;
});
```

`Get` blocks while there is no matching `Put`, while `Put` enqueues data without waiting for a result ([AsyncBuffer.cs:8-31](code/Examples/1_AsyncBuffer.cs#L8-L31)). The rule is still available after each match, so it represents an ongoing protocol rather than one finite operation.

An endpoint's messages are FIFO within that endpoint's `List`: async dequeue takes the first entry or range ([AsyncMethod.cs:39-67](code/ZsK.Joins/Methods/AsyncMethod.cs#L39-L67)), and sync dequeue does likewise ([SyncMethod.cs:42-77](code/ZsK.Joins/Methods/SyncMethod.cs#L42-L77)). Chords sharing an endpoint are scanned in registration order. This provides useful local ordering, but it is not a global scheduling or fairness guarantee.

### TAP: operations and completion

In TAP, the fundamental object is an asynchronous operation represented by a Task-like value. A TAP method “uses a single method to represent the initiation and completion of an asynchronous operation,” with a Task or Task result carrying completion ([Microsoft, TAP overview](https://learn.microsoft.com/en-us/dotnet/standard/asynchronous-programming-patterns/task-based-asynchronous-pattern-tap)).

`await` suspends evaluation of the containing `async` method until the operand completes, returns its result, and yields control without blocking the evaluating thread ([Microsoft, `await` operator](https://learn.microsoft.com/en-us/dotnet/csharp/language-reference/operators/await)). The async state machine is language/compiler infrastructure rather than an explicit queue declaration ([Microsoft, Asynchronous programming scenarios](https://learn.microsoft.com/en-us/dotnet/csharp/asynchronous-programming/async-scenarios)).

A TAP version of the simple buffer would normally use a channel:

```csharp
Channel<T> items = Channel.CreateUnbounded<T>();

void Put(T item) => items.Writer.TryWrite(item);
Task<T> GetAsync() => items.Reader.ReadAsync().AsTask();
```

.NET Channels provide FIFO synchronized producer/consumer queues, configurable capacity, multiple producer/consumer policies, and asynchronous reads and writes ([Microsoft, Channels](https://learn.microsoft.com/en-us/dotnet/core/extensions/channels)). That is a close fit for a one-input buffer. A chord becomes more attractive when a transition requires several differently typed inputs at once.

## 2. Side-by-side comparison

| Concern | Repository's join calculus | C# TAP (`Task` + `async`/`await`) |
|---|---|---|
| Basic abstraction | Message endpoints plus persistent matching rules | Operation objects representing one eventual completion |
| Primary question | “Which required messages are now simultaneously available?” | “Has this operation completed, and with what result?” |
| Continuation model | Chord body runs after consuming a matching set | Compiler-generated continuation resumes after `await` |
| Waiting | A synchronous endpoint waits on a `ManualResetEvent` | `await` suspends control flow without blocking that thread |
| Fire-and-forget style | Asynchronous endpoint queues a message and returns `null` | Usually a `Task` is still returned and can be awaited, inspected, or observed |
| Result | Only synchronous chord participants can receive chord-body results/`Return` values | `Task<T>` carries the result of one operation |
| Multi-party matching | First-class: `a & b & c` and `n*a` | Not first-class; compose tasks or write coordinator logic |
| Repetition | A chord remains registered for future messages | A Task completes once; repeated waits require a loop or new tasks |
| Composition style | Rule declarations over a protocol/state space | Sequential-looking control flow plus combinators |
| Scheduler choice | Explicit synchronous, inline `Continue`, thread pool, new thread, or `SynchronizationContext` modes ([Classes.cs:52-83](code/ZsK.Joins/Chords/Classes.cs#L52-L83)) | The awaitable controls continuation notification; context capture, `Task.Run`, task schedulers, and custom awaiters are separate choices |
| Context capture | Captures `SynchronizationContext.Current` when `Joiner` is constructed ([Joiner.cs:30-33](code/ZsK.Joins/Chords/Joiner.cs#L30-L33)); uses `Send` for sync chords and `Post` for async chords | `await` normally captures the relevant context and resumes through it unless configured otherwise |
| Error model | Incomplete and inconsistent; several asynchronous exceptions cannot be observed | Faulted Tasks retain exceptions; `await` rethrows them at the continuation |
| Cancellation | No `CancellationToken` support | Standard cooperative cancellation conventions |
| Backpressure | Async endpoint queues are unbounded in this implementation | Channels can be bounded; Task itself does not model a queue |
| Integration | Library-specific methods and delegates | Native language and BCL support across I/O, UI, databases, HTTP, and parallel APIs |
| Maturity | Explicitly experimental/no tests/not for production ([README.md:17-22](README.md#L17-L22)) | Recommended .NET asynchronous design pattern |

## 3. What `async` means here versus in C#

The two names can easily mislead:

```csharp
public class @async { }  // Repository marker type

public @async Invoked(params object[] arguments) {
    var message = new AsyncMessage(this, arguments);
    joiner.TryMatch(message);
    return null;
}
```

`@async` is only a return-type marker, and `Invoked` performs matching before returning ([Classes.cs:218](code/ZsK.Joins/Chords/Classes.cs#L218), [AsyncMethod.cs:70-80](code/ZsK.Joins/Methods/AsyncMethod.cs#L70-L80)). It does **not** mean the compiler has created an asynchronous state machine.

By contrast, C# `async` permits `await`; an `async` method executes synchronously until it reaches an incomplete awaitable, then returns control to its caller. `async` itself does not require a new thread ([Microsoft, TAP overview](https://learn.microsoft.com/en-us/dotnet/standard/asynchronous-programming-patterns/task-based-asynchronous-pattern-tap)).

Therefore, these statements are not equivalent:

```csharp
await GetAsync();     // suspends this method; the thread is free
Get();                // synchronous join call waits for a message match
Signal();             // join message enqueue; call may still execute a chord inline
```

In particular, the README's “asynchronous messages never block” description is only a high-level intent ([README.md:3](README.md#L3)). Sending takes locks, and a purely asynchronous chord using `Continue` executes its body inline from `AsyncLookup`, while the outer `lookupLock` is still held ([Joiner.cs:72-96](code/ZsK.Joins/Chords/Joiner.cs#L72-L96), [AsyncChord.cs:54-64](code/ZsK.Joins/Chords/AsyncChord.cs#L54-L64)). A long body can therefore delay the sending caller and all other joins on that `Joiner`. `Pool`, `Spawn`, and `SyncContext` change where the work runs, but matching still has to acquire the same lock.

## 4. The most important functional differences

### 4.1 Declarative n-way synchronization versus single-operation completion

A chord directly expresses conjunction:

```csharp
(a & b & 3*c).Do((A x, B y, C[] zs) => ...);
```

The engine waits until one `a`, one `b`, and three `c` messages are present and then consumes exactly that set. Multiplicity is added into a method/count dictionary; the ordered method list determines body argument order, and repeated endpoint arguments are converted into arrays ([Chord.cs:67-96](code/ZsK.Joins/Chords/Chord.cs#L67-L96), [Chord.cs:137-174](code/ZsK.Joins/Chords/Chord.cs#L137-L174)).

The examples show two useful forms:

- `n*join` is a reusable barrier joining the next group of `n` callers ([JoinMany.cs:7-19](code/Examples/4_JoinMany.cs#L7-L19)).
- `wait & n*signal` accumulates independent signals and releases a waiter after enough arrive ([WaitForMany.cs:7-22](code/Examples/5_WaitForMany.cs#L7-L22)).

TAP's nearest common analogue is `Task.WhenAll`, which creates one Task completing when all supplied Tasks complete ([Microsoft, `Task.WhenAll`](https://learn.microsoft.com/en-us/dotnet/api/system.threading.tasks.task.whenall)). The distinction is deeper than syntax:

- `WhenAll` observes a fixed set of already-created operations.
- A join chord remains installed and consumes many future waves of messages.
- `WhenAll` knows task identity, completion, result, fault, and cancellation.
- A chord defines a rule over anonymous queued occurrences.

It is possible to build reusable join behavior with TAP, but doing so requires an explicit coordinator and storage for unmatched events. It is not just `WhenAll`.

### 4.2 Blocking rendezvous versus asynchronous suspension

Synchronous join endpoints wait through `ManualResetEvent.WaitOne`; an unmatched sync call occupies a thread until the chord completes ([SyncMessage.cs:115-152](code/ZsK.Joins/Messages/SyncMessage.cs#L115-L152)). TAP `await` instead returns control to the caller and resumes the state machine later.

This difference is operationally significant for scalability:

- Thousands of unmatched synchronous join calls can tie up thousands of blocked threads or thread-pool workers.
- Thousands of incomplete Tasks usually do not each require a blocked thread.
- The repository's async endpoints avoid waiting for a result, but they are not sufficient to turn a blocked sync participant into an efficient suspension point.

The synchronous buffer demonstrates the rendezvous tradeoff: both `Put` and `Get` block until a matching counterpart exists ([SyncBuffer.cs:7-25](code/Examples/2_SyncBuffer.cs#L7-L25)). In the asynchronous buffer, `Put` can queue values while `Get` waits. A bounded channel can express the TAP counterpart with bounded capacity, while the repository's bounded buffer expresses capacity as `emptySlot` and `fullSlot` async message counts ([BoundedBuffer.cs:7-46](code/Examples/3_BoundedBuffer.cs#L7-L46)).

### 4.3 A protocol/state-machine model versus a lexical state machine

Join patterns make state transitions data. The reader/writer example has asynchronous messages representing `Idle`, `Readers(n)`, and `Writer`; each chord consumes an operation plus a state token and emits the next state token ([ReaderWriterLock.cs:7-93](code/Examples/6_ReaderWriterLock.cs#L7-L93)).

This naturally models:

- finite or symbolic state machines;
- lock states;
- bounded resources;
- rendezvous and handoff;
- mutable data represented as a single consumable state message;
- rules that accept events in different orders.

The repository also illustrates a writer-preference policy by transitioning `Readers(n)` to `FewerReaders(n)`, so later reader acquisitions have no matching state rule while existing readers drain and the writer waits ([FairReaderWriterLock.cs:57-98](code/Examples/7_FairReaderWriterLock.cs#L57-L98)).

TAP can implement all of these protocols, but an `async` method is most naturally one lexical flow:

```csharp
await gate.EnterReadAsync();
try { ... }
finally { gate.ExitRead(); }
```

Building a reader/writer policy then usually belongs in a dedicated synchronization type rather than in the method's async syntax. TAP excels at representing the caller's sequential story; joins excel at representing a collection of concurrent transition rules.

### 4.4 One-shot operations versus reusable event occurrences

A Task is normally a one-shot completion object. A caller can await the same Task repeatedly, but it will retain the same result or exception. A join endpoint is a name to which any number of occurrences can be sent over time. Chords consume the occurrences one wave at a time.

This is why “wait for three signals” has a different shape:

```csharp
// Join: persistent rule, the next three Signal occurrences
(wait & 3*signal).Do(() => { });

// TAP: three identified operations or a loop over a channel/event source
await Task.WhenAll(signal1, signal2, signal3);
```

TAP is clearer when signals are operations with identities and results. The join expression is clearer when arrivals are anonymous events and the rule should remain active.

## 5. Error propagation

This area is where the repository is least interchangeable with TAP.

### TAP

In TAP, a faulted Task stores the exception and `await` observes it. A canceled operation completes through cancellation state, and a caller typically supplies a `CancellationToken` under the documented cancellation convention ([Microsoft, TAP overview](https://learn.microsoft.com/en-us/dotnet/standard/asynchronous-programming-patterns/task-based-asynchronous-pattern-tap), [Microsoft, Task cancellation](https://learn.microsoft.com/en-us/dotnet/standard/parallel-programming/task-cancellation)).

### This join implementation

Error behavior depends on the chord's scheduling mode:

- A synchronous body invoked inline unwraps `TargetInvocationException` and throws the inner exception to the primary caller ([SyncChord.cs:60-89](code/ZsK.Joins/Chords/SyncChord.cs#L60-L89)).
- Non-primary synchronous callers are released through `Return`/cleanup tracking ([Joiner.cs:200-215](code/ZsK.Joins/Chords/Joiner.cs#L200-L215), [SyncMethod.cs:106-165](code/ZsK.Joins/Methods/SyncMethod.cs#L106-L165)).
- A `Spawn` body catches and discards all exceptions ([AsyncChord.cs:95-103](code/ZsK.Joins/Chords/AsyncChord.cs#L95-L103)).
- A `Pool` callback or `SynchronizationContext.Post` callback has no returned Task through which a later exception can be observed ([AsyncChord.cs:66-91](code/ZsK.Joins/Chords/AsyncChord.cs#L66-L91)).
- A synchronous body does not have a `finally` that wakes all participants and unregisters them. If the body throws before cleanup, a participant may remain waiting ([Joiner.cs:200-215](code/ZsK.Joins/Chords/Joiner.cs#L200-L215)).
- `WakeUpAndThrow` stores an exception on `SyncMessage`, but neither `Wait` nor `WaitWithTimeout` checks or throws that field ([SyncMessage.cs:125-152](code/ZsK.Joins/Messages/SyncMessage.cs#L125-L152)).

There is no first-class cancellation on a pending message. The timeout path is also not usable: `RemoveFromQueue` and `OnTimeOut` throw `NotImplementedException`, and the boolean from `WaitOne` is named/used inconsistently as `timedOut` ([SyncMessage.cs:111-123](code/ZsK.Joins/Messages/SyncMessage.cs#L111-L123), [Joiner.cs:175-194](code/ZsK.Joins/Chords/Joiner.cs#L175-L194)).

The practical result is that TAP is far safer for observable async failures. The join library would need per-match completion objects—or a Task-backed endpoint API—to approach TAP semantics.

## 6. Scheduling and thread affinity

Both models can control where code executes, but they package scheduling differently.

The join DSL selects a body strategy:

- `.Do(...)` selects synchronous execution for synchronous chords ([MethodBase.cs:151-154](code/ZsK.Joins/Methods/MethodBase.cs#L151-L154)).
- `.Continue(...)` runs an async body on the completing sender during matching.
- `.Pool(...)` queues the body to `ThreadPool.QueueUserWorkItem`.
- `.Spawn(...)` creates a new `Thread`.
- `.SyncContext(...)` uses `SynchronizationContext.Send` for synchronous chords or `Post` for async chords ([AsyncChord.cs:48-105](code/ZsK.Joins/Chords/AsyncChord.cs#L48-L105), [SyncChord.cs:60-89](code/ZsK.Joins/Chords/SyncChord.cs#L60-L89)).

The important distinction is that this is explicit callback placement. TAP's `await` is not a scheduler by itself; it observes an awaitable and arranges a continuation. Actual I/O completion, `Task.Run`, the captured synchronization context, and custom task/awaiter behavior determine execution placement. Modern .NET's asynchronous I/O is designed around non-blocking completion, unlike the repository's `ManualResetEvent`-based synchronous calls.

## 7. Ordering, atomicity, and races

The engine serializes queue changes and chord lookup through one lock per `Joiner` ([Joiner.cs:35-52](code/ZsK.Joins/Chords/Joiner.cs#L35-L52)). For a successful match, all required messages are removed before body execution. This makes the match/dequeue transition atomic relative to other matching operations on the same `Joiner`.

There are still limits:

1. **Endpoint FIFO is local.** If `a1`, `b1`, and `c1` arrive from different threads, the rule that fires is determined by the lock acquisition/order and registration scans, not by a globally specified partial order.
2. **Chord priority is registration order.** A newly arriving message triggers a scan of the endpoint's chord list ([Joiner.cs:72-87](code/ZsK.Joins/Chords/Joiner.cs#L72-L87), [Joiner.cs:114-129](code/ZsK.Joins/Chords/Joiner.cs#L114-L129)).
3. **No fairness guarantee is visible.** Local FIFO and policy-design rules can produce fair behavior for intended examples, but the implementation contains no general fairness mechanism.
4. **Async body execution order is not guaranteed after queueing.** `Pool`, `Spawn`, and `SynchronizationContext.Post` only schedule later execution. A later match's body can run before an earlier match's body after matching.
5. **Body state must still be synchronized.** Atomic message consumption does not protect arbitrary objects mutated by the chord body after the lookup lock has been released.

Tasks have similar caveats: concurrent Tasks and continuations are not globally ordered unless the program imposes that order. `await` guarantees the sequential order of one flow, while `WhenAll` waits for all independent operations but does not execute them in listed order. Channels provide a defined FIFO handoff mechanism where that is needed, but task creation alone provides no queue semantics.

## 8. What can be done in one model but not the other?

“Can” needs to be separated into **native expression**, **standard-library emulation**, and **impossible in principle**.

### Most naturally native to joins

1. **Reusable atomic multi-source matching.**  
   `credit & debit & audit` can consume all three occurrences only when all are available. This is a native pattern, not a task chain.
2. **Multiplicity over anonymous events.**  
   `n*signal` expresses a count without naming `n` Task objects.
3. **Multiple synchronous callers participating in one rendezvous.**  
   `3*Join()` releases three callers as one match ([JoinMany.cs:7-19](code/Examples/4_JoinMany.cs#L7-L19)).
4. **Protocol rules represented as state tokens.**  
   The reader/writer examples encode legal and illegal transitions directly as chords.
5. **Choice among persistent rules sharing channels.**  
   Message arrivals search registered chords, allowing a state-dependent rule set.

These can be emulated with Tasks, Channels, locks, wait handles, semaphores, `Barrier`, and a coordinator, but the rule itself is not a standard TAP primitive.

### Most naturally native to TAP

1. **Non-blocking asynchronous I/O.**  
   HTTP, streams, databases, and similar APIs return awaitable completion objects and let the thread return while I/O is pending.
2. **Observable completion of an individual operation.**  
   A Task exposes successful, faulted, and canceled completion, while a join async message returns `null`.
3. **Returning one asynchronous result.**  
   `Task<T>` naturally carries `T`; a join chord must route a result through a primary synchronous call or invent a result message protocol.
4. **Composition as sequential-looking code.**

   ```csharp
   var profile = await LoadProfileAsync(id);
   var posts = await LoadPostsAsync(profile.Id);
   return Combine(profile, posts);
   ```

5. **Exception and cancellation propagation through call stacks.**  
   TAP carries both across `await`; this library lacks both as usable general mechanisms.
6. **One-shot combinators.**  
   `WhenAll`, `WhenAny`, `Parallel.ForEachAsync`, and channel `ReadAsync` are directly available without defining message patterns.
7. **Efficient suspension without occupying a thread.**  
   A synchronous join endpoint blocks; TAP's await is a state machine continuation.

One could build Task-like behavior over messages, but this repository does not include it. Its `BeginInvoke<T>(F<T> continuation)` method is empty, and the README explicitly lists `async` support as missing ([SyncMethod.cs:95-98](code/ZsK.Joins/Methods/SyncMethod.cs#L95-L98), [README.md:17](README.md#L17)).

### Not possible only because of a mathematical limitation

There is no ordinary computation expressible by one model but impossible for the other in an unrestricted C# program. Both can encode state, queues, callbacks, and synchronization. The meaningful difference is:

- how directly the required protocol can be named;
- whether the runtime gives the developer reliable completion and failure semantics;
- whether the approach consumes threads while waiting; and
- how much machinery must be maintained manually.

## 9. Capability matrix

| Capability | Join calculus (this repo) | Task/`await` |
|---|:---:|:---:|
| Wait for several named Task operations | Requires custom bridge | Native with `WhenAll` |
| Atomically consume a multi-endpoint message set | **Native** | Emulated with coordinator/channels |
| Consume repeated groups such as next three arrivals | **Native** | Loop/counter/coordinator |
| Async I/O without a blocked thread | No built-in bridge | **Native** |
| Capture a single asynchronous method result | No; async endpoints return marker/null | **Native** via `Task<T>` |
| Release multiple blocked callers in one rendezvous | **Native**, though thread-blocking | Emulated with barriers/gates |
| Return results to several sync participants | Supported by primary-body/`Return` mechanism, but fragile | Each participant can have its own Task |
| Error propagation from detached body | Unreliable or absent | **Native** for awaited Tasks |
| Cooperative cancellation of queued/pending work | No | **Native convention** |
| Bounded buffering/backpressure | Can be encoded with token messages | Native in bounded channels/semaphores; not in a bare Task |
| UI-context marshaling | `SyncContext` mode | Context capture/configurable continuation |
| Type-safe signature validation | Checked at chord-body setup, with overload restrictions | Compiler-checked method/await typing |
| Persistent declarative rules | **Native** | Coordinator/actor required |
| Production diagnostics/tooling | Weak; no tests and TODO-heavy failure paths | Mature debugger, analyzers, profilers, and BCL APIs |

## 10. Performance and maintainability

No benchmark is present, so this report cannot make a numerical performance claim. The source does reveal structural costs:

- A `Joiner` uses one main lock for matching and chord changes; the README explicitly says this limits performance ([Joiner.cs:35-52](code/ZsK.Joins/Chords/Joiner.cs#L35-L52), [README.md:21-22](README.md#L21-L22)).
- Queue operations use `List<T>`, including `RemoveAt(0)` and `RemoveRange(0, count)`, which can shift remaining items ([AsyncMethod.cs:39-67](code/ZsK.Joins/Methods/AsyncMethod.cs#L39-L67)).
- Chord bodies use reflection-based `DynamicInvoke` ([AsyncChord.cs:48-105](code/ZsK.Joins/Chords/AsyncChord.cs#L48-L105), [SyncChord.cs:60-89](code/ZsK.Joins/Chords/SyncChord.cs#L60-L89)).
- `Continue` can execute arbitrary body code under the matching lock, increasing contention.
- Each synchronous wait uses a `ManualResetEvent`.
- `Spawn` creates a full thread per selected chord body.

TAP also has allocations and scheduling costs, especially for async state machines and continuations, but its primary benefit is usually not lower CPU instruction count. Its benefit is scalable use of threads during I/O waits, standard composition, and mature runtime/API integration.

For maintenance, the join syntax is concise when the desired condition is naturally conjunctive. The large generated overload surfaces and runtime signature checks reveal an API limitation: this code predates generic language features that would make more of the contract composable and type-checkable. The README itself says the implementation does not use newer C#/.NET features ([README.md:17](README.md#L17)).

## 11. Choosing between them

Choose ordinary TAP when the problem is primarily:

- an I/O operation with one eventual result;
- a sequential workflow that waits non-blockingly;
- a fan-out/fan-in over a known Task set;
- code that needs standard cancellation, exceptions, or library interoperability.

Choose a join-style model when the problem is primarily:

- waiting for heterogeneous occurrences to arrive;
- consuming multiple events atomically;
- encoding a concurrent protocol as transition rules;
- coordinating several blocked synchronous callers;
- building a state machine whose state can be represented by consumable messages.

For production C# today, it is usually preferable to combine TAP with `System.Threading.Channels`, `SemaphoreSlim`, `AsyncAutoResetEvent`/custom gates, barriers, actors, or a dedicated coordinator. That reproduces many join patterns while retaining Task cancellation, errors, debugging, and ecosystem integration.

For an educational comparison, this repository successfully demonstrates the ergonomic core of join calculus: synchronization intent becomes a readable set of message equations. But it should not be treated as a replacement for C# `async`/`await`, or as a production-quality asynchronous runtime.

## Primary external references

- Microsoft, [Task-based Asynchronous Pattern (TAP): Introduction and overview](https://learn.microsoft.com/en-us/dotnet/standard/asynchronous-programming-patterns/task-based-asynchronous-pattern-tap)
- Microsoft, [`await` operator](https://learn.microsoft.com/en-us/dotnet/csharp/language-reference/operators/await)
- Microsoft, [Asynchronous programming scenarios](https://learn.microsoft.com/en-us/dotnet/csharp/asynchronous-programming/async-scenarios)
- Microsoft, [`Task.WhenAll`](https://learn.microsoft.com/en-us/dotnet/api/system.threading.tasks.task.whenall)
- Microsoft, [`Task.WhenAny`](https://learn.microsoft.com/en-us/dotnet/api/system.threading.tasks.task.whenany)
- Microsoft, [Task cancellation](https://learn.microsoft.com/en-us/dotnet/standard/parallel-programming/task-cancellation)
- Microsoft, [Channels](https://learn.microsoft.com/en-us/dotnet/core/extensions/channels)

## Bottom line

The central comparison is **coordination-by-pattern versus suspension-by-completion**. Join calculus asks the runtime to fire a persistent rule when several message conditions hold. TAP asks it to resume one operation when a Task-like operation completes. The join model is more direct for n-way rendezvous and message-encoded protocols; TAP is more direct, scalable, observable, and composable for ordinary asynchronous C# operations. Both are expressive enough to emulate the other at the application level, but the emulation cost is large enough that the choice changes the natural architecture of the program.
