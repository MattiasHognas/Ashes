// expect: used! 2640 0no machine 3 1008 406
// The declining helper is used: called once, its result printed before the rest.
// A caller generic in the error type matches a generic callee's `Ok(list)` result twice and builds
// its own result from the `Error` constructor's field: the handed-over `Ok` cell is released behind
// that result, which has no place for the list. Callers with a resolved error type, an error
// type holding the list's element type and a loop; values read after 1,000 further allocations.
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

let pairUp resolve (indices: List(Int)) =
    (let prepared = prepareJobs(resolve)(indices)([])
    in
        let first =
            match prepared with
                | Error(_message) -> 0
                | Ok(jobs) -> sumJobs(jobs)(0)
        in
            match prepared with
                | Error(message) -> (first, Some(message))
                | Ok(jobs) -> (first + sumJobs(jobs)(0), None))

let listFailing (_unit: Unit) =
    if getpid(Unit) > 0
    then Error([Job(jobIndex = 3, jobPid = 4), Job(jobIndex = 5, jobPid = 6)])
    else Ok(7)

let showPair p =
    match p with
        | (total, None) ->
            let noise = churn(1000)([])
            in Ashes.Text.fromInt(total + Ashes.Collection.List.length(noise))
        | (total, Some(message)) -> Ashes.Text.fromInt(total) + message

let showJobs p =
    match p with
        | (total, None) -> Ashes.Text.fromInt(total)
        | (total, Some(jobs)) ->
            let noise = churn(1000)([])
            in Ashes.Text.fromInt(total + sumJobs(jobs)(0) + Ashes.Collection.List.length(noise))

let recursive repeat n acc =
    if n == 0
    then acc
    else
        repeat(n - 1)(acc + Ashes.Text.byteLength([]
        |> range(n)
        |> pairUp(resolve)
        |> showPair))

Ashes.IO.print(usedThunk(Unit) + " " + showPair([]
|> range(40)
|> pairUp(resolve)) + " " + showPair([]
|> range(40)
|> pairUp(failing)) + " " + showJobs([]
|> range(40)
|> pairUp(listFailing)) + " " + Ashes.Text.fromInt(repeat(100)(0)))
