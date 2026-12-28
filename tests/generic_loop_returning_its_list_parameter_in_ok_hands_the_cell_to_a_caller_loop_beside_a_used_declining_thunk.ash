// expect: used! 800 1000
// The declining helper is used: called once, its result printed before the rest.
// The loop of the companion test asked by a caller loop that keeps one element of each result:
// every run's handed-over cell is released at the caller's back edge, the kept element read after
// 1,000 further allocations.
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

let firstJob (jobs: List(Job)) =
    match jobs with
        | [] -> None
        | job :: _rest -> Some(job)

let recursive collect resolve (n: Int) (indices: List(Int)) (found: List(Job)) =
    if n == 0
    then Ok(found)
    else
        match prepareJobs(resolve)(indices)([]) with
            | Error(message) -> Error(message)
            | Ok(jobs) ->
                match firstJob(jobs) with
                    | None -> collect(resolve)(n - 1)(indices)(found)
                    | Some(job) -> collect(resolve)(n - 1)(indices)(job :: found)

let recursive latest resolve (n: Int) (indices: List(Int)) (last: List(Job)) =
    if n == 0
    then Ok(last)
    else
        match prepareJobs(resolve)(indices)([]) with
            | Error(message) -> Error(message)
            | Ok(jobs) -> latest(resolve)(n - 1)(indices)(jobs)

let show r =
    match r with
        | Ok(jobs) ->
            0
            |> sumJobs(jobs)
            |> Ashes.Text.fromInt
        | Error(message) -> message

let recursive drive i acc =
    if i == 0
    then acc
    else
        match latest(resolve)(i % 5)(range(3)([]))([]) with
            | Ok(job :: _rest) -> drive(i - 1)(job :: acc)
            | Ok([]) -> drive(i - 1)(acc)
            | Error(_message) -> drive(i - 1)(acc)

let kept = drive(1000)([])

let noise = churn(1000)([])

Ashes.IO.print(usedThunk(Unit) + " " + Ashes.Text.fromInt(sumJobs(kept)(0)) + " " + Ashes.Text.fromInt(Ashes.Collection.List.length(noise)))
