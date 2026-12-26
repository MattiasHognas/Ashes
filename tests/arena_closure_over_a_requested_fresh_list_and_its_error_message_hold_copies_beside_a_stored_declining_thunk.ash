// expect: used! 0 1 3 5000050000 | 0 1 3 5000050000 | no machine 3 | 1000
// A caller asks a generic loop for its whole `Result` so that the loop's fresh list is handed over.
// Its `Ok` arm returns an arena closure over the list and its `Error` arm an arena cell around the
// message. Each arena holder gets its own copy of the part, so the handed-over result is released
// at the caller's return. Lists of 0, 1, 2 and 100,000 jobs and a failing resolver, each read after
// 1,000 further allocations.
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

let forward resolve (indices: List(Int)) = prepareJobs(resolve)(indices)([])

let summer resolve (indices: List(Int)) =
    if Ashes.Collection.List.length(indices) > 200000
    then Error("too many")
    else
        match forward(resolve)(indices) with
            | Error(message) -> Error(message)
            | Ok(jobs) ->
                Ok(given (start) -> sumJobs(jobs)(start))

let showSummer r =
    match r with
        | Ok(total) ->
            0
            |> total
            |> Ashes.Text.fromInt
        | Error(message) -> message

let sizes = [0, 1, 2, 100000]

let built =
    Ashes.Collection.List.map(given (n) ->
        []
        |> range(n)
        |> summer(resolve))(sizes)

let failed =
    []
    |> range(5)
    |> summer(failing)

let spare = churn(1000)([])

let shown =
    built
    |> Ashes.Collection.List.map(showSummer)
    |> Ashes.Text.join(" ")

let again =
    built
    |> Ashes.Collection.List.map(showSummer)
    |> Ashes.Text.join(" ")

Ashes.IO.print(usedThunk(0) + " " + shown + " | " + again + " | " + showSummer(failed) + " | " + Ashes.Text.fromInt(Ashes.Collection.List.length(spare)))
