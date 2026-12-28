// expect: 0 36 72 36000 no machine 3 | 0 2 1000 | 0 36 36 | 1000
// A loop matching on a call that returns `Ok(reverse(acc))` in an arena cell owns the handed-over
// cell for one run: the back edge releases it behind the successor, which may keep an element of the
// list or the list itself. Zero, one, two and 1,000 runs, read after 1,000 further allocations.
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

let firstJob (jobs: List(Job)) =
    match jobs with
        | [] -> None
        | job :: _rest -> Some(job)

let recursive rounds resolve (n: Int) (indices: List(Int)) (total: Int) =
    if n == 0
    then
        if total < 0
        then Error("negative")
        else Ok(total)
    else
        match prepareJobs(resolve)(indices)([]) with
            | Error(message) -> Error(message)
            | Ok(jobs) -> rounds(resolve)(n - 1)(indices)(total + sumJobs(jobs)(0))

let recursive collect resolve (n: Int) (indices: List(Int)) (found: List(Job)) =
    if n == 0
    then
        if Ashes.Collection.List.length(found) > 1000000
        then Error("many")
        else Ok(found)
    else
        match prepareJobs(resolve)(indices)([]) with
            | Error(message) -> Error(message)
            | Ok(jobs) ->
                match firstJob(jobs) with
                    | None -> collect(resolve)(n - 1)(indices)(found)
                    | Some(job) -> collect(resolve)(n - 1)(indices)(job :: found)

let recursive latest resolve (n: Int) (indices: List(Int)) (last: List(Job)) =
    if n == 0
    then
        if Ashes.Collection.List.length(last) > 1000000
        then Error("many")
        else Ok(last)
    else
        match prepareJobs(resolve)(indices)([]) with
            | Error(message) -> Error(message)
            | Ok(jobs) -> latest(resolve)(n - 1)(indices)(jobs)

let showTotal r =
    match r with
        | Ok(total) -> Ashes.Text.fromInt(total)
        | Error(message) -> message

let showJobs r =
    match r with
        | Ok(jobs) ->
            0
            |> sumJobs(jobs)
            |> Ashes.Text.fromInt
        | Error(message) -> message

let none =
    rounds(resolve)(0)(range(8)([]))(0)

let one =
    rounds(resolve)(1)(range(8)([]))(0)

let two =
    rounds(resolve)(2)(range(8)([]))(0)

let many =
    rounds(resolve)(1000)(range(8)([]))(0)

let failed =
    rounds(failing)(1000)(range(8)([]))(0)

let noHeads =
    collect(resolve)(0)(range(8)([]))([])

let twoHeads =
    collect(resolve)(2)(range(8)([]))([])

let manyHeads =
    collect(resolve)(1000)(range(8)([]))([])

let noList =
    latest(resolve)(0)(range(8)([]))([])

let oneList =
    latest(resolve)(1)(range(8)([]))([])

let lastList =
    latest(resolve)(1000)(range(8)([]))([])

let noise = churn(1000)([])

Ashes.IO.print(showTotal(none) + " " + showTotal(one) + " " + showTotal(two) + " " + showTotal(many) + " " + showTotal(failed) + " | " + showJobs(noHeads) + " " + showJobs(twoHeads) + " " + showJobs(manyHeads) + " | " + showJobs(noList) + " " + showJobs(oneList) + " " + showJobs(lastList) + " | " + Ashes.Text.fromInt(Ashes.Collection.List.length(noise)))
