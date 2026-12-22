// expect: 0 1420 2840 142000000 no machine 3
// A caller generic in the error type matches the handed-over `Ok(list)` twice and returns
// `Error(message)` or a count: run 0, 1, 2 and 100,000 times in a loop, each cell released.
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

let twice resolve (indices: List(Int)) =
    (let prepared = prepareJobs(resolve)(indices)([])
    in
        let first =
            match prepared with
                | Error(_message) -> -1
                | Ok(jobs) -> sumJobs(jobs)(0)
        in
            let noise = churn(1000)([])
            in
                match prepared with
                    | Error(message) -> Error(message)
                    | Ok(jobs) -> Ok(first + sumJobs(jobs)(0) + Ashes.Collection.List.length(noise)))

let show r =
    match r with
        | Ok(total) -> Ashes.Text.fromInt(total)
        | Error(message) -> message

let recursive repeat n acc =
    if n == 0
    then acc
    else
        match []
        |> range(20)
        |> twice(resolve) with
            | Ok(total) -> repeat(n - 1)(acc + total)
            | Error(_message) -> repeat(n - 1)(acc - 1)

Ashes.IO.print(Ashes.Text.fromInt(repeat(0)(0)) + " " + Ashes.Text.fromInt(repeat(1)(0)) + " " + Ashes.Text.fromInt(repeat(2)(0)) + " " + Ashes.Text.fromInt(repeat(100000)(0)) + " " + show([]
|> range(4)
|> twice(failing)))
