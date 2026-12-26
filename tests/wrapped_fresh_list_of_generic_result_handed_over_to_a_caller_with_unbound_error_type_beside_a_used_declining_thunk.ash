// expect: 41000 no machine 3 | 40 1 0 | 860 52 | 1000
// A caller whose error type is still a variable where the call is lowered keeps a handed-over cell
// only when it is the `Ok` the callee can wrap: a loop, a forwarder whose result is dropped, a match
// that binds nothing, and a record storing the result, read after 1,000 further allocations.
// Beside a used declining thunk.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

external getpid() -> Int

type Job =
    | jobIndex: Int
    | jobPid: Int

let prepareJob resolve (index: Int) =
    match resolve(Unit) with
        | Error(message) -> Error(message)
        | Ok(machine) ->
            let _ = getpid(Unit)
            in Ok(Job(jobIndex = index, jobPid = machine))

let recursive prepareJobs resolve (indices: List(Int)) (acc: List(Job)) =
    match indices with
        | [] ->
            acc
            |> Ashes.Collection.List.reverse
            |> Ok
        | index :: rest ->
            match prepareJob(resolve)(index) with
                | Error(message) -> Error(message)
                | Ok(job) -> prepareJobs(resolve)(rest)(job :: acc)

let recursive sumJobs (jobs: List(Job)) (total: Int) =
    match jobs with
        | [] -> total
        | Job { jobIndex = index } :: rest -> sumJobs(rest)(total + index)

let recursive churn n acc =
    if n == 0
    then acc
    else churn(n - 1)("c" + Ashes.Text.fromInt(n) :: acc)

let recursive range n acc =
    if n == 0
    then acc
    else range(n - 1)(n :: acc)

let resolve (_unit: Unit) =
    if getpid(Unit) < 0
    then Error("no machine")
    else Ok(7)

let failing (_unit: Unit) =
    if getpid(Unit) > 0
    then
        Error("no machine " + Ashes.Text.fromInt([]
        |> range(3)
        |> Ashes.Collection.List.length))
    else Ok(7)

type Box =
    | boxed: Result(Str, List(Job))
    | count: Int

let forward resolve (indices: List(Int)) = prepareJobs(resolve)(indices)([])

let recursive rounds resolve (n: Int) (indices: List(Int)) (total: Int) =
    if n == 0
    then Ok(total)
    else
        match prepareJobs(resolve)(indices)([]) with
            | Error(message) -> Error(message)
            | Ok(jobs) -> rounds(resolve)(n - 1)(indices)(total + sumJobs(jobs)(0))

let dropsIt resolve (indices: List(Int)) =
    (let _ = forward(resolve)(indices)
    in Ashes.Collection.List.length(indices))

let dropsTyped resolve (indices: List(Int)) =
    match forward(resolve)(indices) with
        | Error(_message) -> 0
        | Ok(_jobs) -> 1

let store resolve (indices: List(Int)) = Box(boxed = prepareJobs(resolve)(indices)([]), count = Ashes.Collection.List.length(indices))

let total (box: Box) =
    match box with
        | Box { boxed = Ok(jobs), count = count } -> sumJobs(jobs)(count)
        | Box { boxed = Error(message), count = count } -> count + Ashes.Text.length(message)

let showTotal r =
    match r with
        | Ok(sum) -> Ashes.Text.fromInt(sum)
        | Error(message) -> message

let looped =
    rounds(resolve)(50)(range(40)([]))(0)

let failed =
    rounds(failing)(50)(range(4)([]))(0)

let dropped =
    []
    |> range(40)
    |> dropsIt(resolve)

let typed =
    []
    |> range(40)
    |> dropsTyped(resolve)

let typedFailed =
    []
    |> range(40)
    |> dropsTyped(failing)

let stored =
    []
    |> range(40)
    |> store(resolve)

let storedFailed =
    []
    |> range(40)
    |> store(failing)

let noise = churn(1000)([])

Ashes.IO.print(showTotal(looped) + " " + showTotal(failed) + " | " + Ashes.Text.fromInt(dropped) + " " + Ashes.Text.fromInt(typed) + " " + Ashes.Text.fromInt(typedFailed) + " | " + Ashes.Text.fromInt(total(stored)) + " " + Ashes.Text.fromInt(total(storedFailed)) + " | " + Ashes.Text.fromInt(Ashes.Collection.List.length(noise)))
