// expect: 1:7 no machine 3 | 825 | 15 55 15 | 1000
// A generic loop returns `Ok(reverse(acc))` in an arena cell while its error type is a variable, and
// keeps the fresh list in an owned slot. A caller that knows the type asks for the whole result: the
// callee copies the cell onto the reference-counted heap with the list moved in, and the caller owns
// it until its own result is copied. An arm returning an element of the list, a closure over it (the
// call through a forwarder), and a callee whose other `Ok` wraps a borrowed list, each read after
// 1,000 further allocations.
// Beside a used declining thunk: the closure over the list stays an arena value there, so that one
// caller cannot release the cell and withdraws its request.
let thunk f x =
    given (_u) -> f(x)

// The thunk's closures are kept in a list that is read later: its label is held by data, so it
// declines every function type it may be.
let storedThunks =
    [thunk(given (s: Str) -> s + "!")("used"), thunk(given (s: Str) -> s + "?")("kept")]

let usedThunk =
    match storedThunks with
        | t :: _ -> t
        | [] ->
            thunk(given (s: Str) -> s + "?")("none")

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

let recursive prepareOr resolve (spare: List(Job)) (indices: List(Int)) (acc: List(Job)) =
    match indices with
        | [] ->
            if Ashes.Collection.List.length(acc) > 30
            then Ok(spare)
            else
                acc
                |> Ashes.Collection.List.reverse
                |> Ok
        | index :: rest ->
            match prepareJob(resolve)(index) with
                | Error(message) -> Error(message)
                | Ok(job) -> prepareOr(resolve)(spare)(rest)(job :: acc)

let firstJob (jobs: List(Job)) =
    match jobs with
        | [] -> None
        | job :: _rest -> Some(job)

let forward resolve (indices: List(Int)) = prepareJobs(resolve)(indices)([])

let element resolve (indices: List(Int)) =
    if Ashes.Collection.List.length(indices) > 100
    then Error("too many")
    else
        match prepareJobs(resolve)(indices)([]) with
            | Error(message) -> Error(message)
            | Ok(jobs) ->
                jobs
                |> firstJob
                |> Ok

let summer resolve (indices: List(Int)) =
    if Ashes.Collection.List.length(indices) > 100
    then Error("too many")
    else
        match forward(resolve)(indices) with
            | Error(message) -> Error(message)
            | Ok(jobs) ->
                Ok(given (start) -> sumJobs(jobs)(start))

let spared resolve (mine: List(Job)) (indices: List(Int)) =
    if Ashes.Collection.List.length(indices) > 100
    then Error("too many")
    else
        match prepareOr(resolve)(mine)(indices)([]) with
            | Error(message) -> Error(message)
            | Ok(jobs) ->
                0
                |> sumJobs(jobs)
                |> Ok

let showElement r =
    match r with
        | Ok(Some(Job { jobIndex = index, jobPid = pid })) -> Ashes.Text.fromInt(index) + ":" + Ashes.Text.fromInt(pid)
        | Ok(None) -> "none"
        | Error(message) -> message

let showSummer r =
    match r with
        | Ok(total) ->
            5
            |> total
            |> Ashes.Text.fromInt
        | Error(message) -> message

let showTotal r =
    match r with
        | Ok(total) -> Ashes.Text.fromInt(total)
        | Error(message) -> message

let mine =
    match prepareJobs(resolve)(range(5)([]))([]) with
        | Ok(jobs) -> jobs
        | Error(_message) -> []

let kept =
    []
    |> range(40)
    |> element(resolve)

let failed =
    []
    |> range(40)
    |> element(failing)

let closure =
    []
    |> range(40)
    |> summer(resolve)

let long =
    []
    |> range(40)
    |> spared(resolve)(mine)

let short =
    []
    |> range(10)
    |> spared(resolve)(mine)

let noise = churn(1000)([])

Ashes.IO.print(showElement(kept) + " " + showElement(failed) + " | " + showSummer(closure) + " | " + showTotal(long) + " " + showTotal(short) + " " + Ashes.Text.fromInt(sumJobs(mine)(0)) + " | " + Ashes.Text.fromInt(Ashes.Collection.List.length(noise)))
