// expect: used! 6 7 10 100006 6 6 1000
// The declining helper is used: called once, its result printed before the rest.
// A loop generic in its resolver's error type returns `Ok(found)` of its list parameter: the exit
// keeps the parameter's retain in an owned slot, and a caller knowing the concrete type asks for
// the whole result, so the cell is copied onto the reference-counted heap with that reference and
// handed over. Runs of 0, 1, 2 and 100,000, a caller list passed in and read afterwards, the
// values read after 1,000 further allocations.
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

let mine =
    match prepareJobs(resolve)(range(3)([]))([]) with
        | Ok(jobs) -> jobs
        | Error(_message) -> []

let r0 =
    collect(resolve)(0)(range(4)([]))(mine)

let r1 =
    collect(resolve)(1)(range(4)([]))(mine)

let r2 =
    latest(resolve)(2)(range(4)([]))(mine)

let rn =
    collect(resolve)(100000)(range(2)([]))(mine)

let l0 =
    latest(resolve)(0)(range(4)([]))(mine)

let noise = churn(1000)([])

Ashes.IO.print(usedThunk(Unit) + " " + show(r0) + " " + show(r1) + " " + show(r2) + " " + show(rn) + " " + show(l0) + " " + Ashes.Text.fromInt(sumJobs(mine)(0)) + " " + Ashes.Text.fromInt(Ashes.Collection.List.length(noise)))
