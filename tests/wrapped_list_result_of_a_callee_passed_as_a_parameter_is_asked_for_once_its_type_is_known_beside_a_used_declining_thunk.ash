// expect: used! 1820 no machine 3
// The declining helper is used: called once, its result printed before the rest.
// A callee passed as a parameter is applied where its result type is still unknown, before the
// match that pins it to `Result(Str, List(Job))`: the call's request is made switched off and
// switched on once the body is lowered and the type is known, so the handed-over cell is kept
// and released at the caller's exit. The list is read after 1,000 further allocations.
external getpid() -> Int

type Job =
    | jobIndex: Int
    | jobPid: Int

let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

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

let applyTo prepare resolve (indices: List(Int)) =
    if Ashes.Collection.List.length(indices) > 100
    then Error("too many")
    else
        match prepare(resolve)(indices)([]) with
            | Error(message) -> Error(message)
            | Ok(jobs) ->
                let noise = churn(1000)([])
                in Ok(sumJobs(jobs)(0) + Ashes.Collection.List.length(noise))

let plain resolve (indices: List(Int)) (acc: List(Job)) =
    match resolve(Unit) with
        | Error(message) -> Error(message)
        | Ok(machine) -> Ok(Job(jobIndex = Ashes.Collection.List.length(indices), jobPid = machine) :: acc)

let showTotal r =
    match r with
        | Ok(total) -> Ashes.Text.fromInt(total)
        | Error(message) -> message

Ashes.IO.print(usedThunk(Unit) + " " + showTotal([]
|> range(40)
|> applyTo(prepareJobs)(resolve)) + " " + showTotal([]
|> range(40)
|> applyTo(prepareJobs)(failing)))
