// expect: 5 1820 no machine 3 | 21 55 | p61,p62,p63,p64,p65,p66
// A loop whose error type is not resolved in its own body returns `Ok(reverse(acc))`: the cell is
// built in the arena and holds the reversed list's only reference. A caller matching on the call
// releases the list at the end of the match when the match's result cannot hold the list or a part
// of it. The list is read in the arm after 1,000 further allocations; a match bound by a `let`
// and a non-tail recursive caller release it the same way.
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

let run resolve (indices: List(Int)) =
    if Ashes.Collection.List.length(indices) > 100
    then Error("too many")
    else
        match prepareJobs(resolve)(indices)([]) with
            | Error(message) -> Error(message)
            | Ok(jobs) ->
                let noise = churn(1000)([])
                in Ok(sumJobs(jobs)(0) + Ashes.Collection.List.length(noise))

let recursive nonTail resolve (rounds: Int) (indices: List(Int)) =
    if rounds == 0
    then 0
    else
        let here =
            match prepareJobs(resolve)(indices)([]) with
                | Error(message) -> -Ashes.Text.length(message + "!")
                | Ok(jobs) -> sumJobs(jobs)(0)
        in here + nonTail(resolve)(rounds - 1)(indices)

let recursive collect (prefix: Str) (jobs: List(Job)) (acc: List(Str)) =
    match jobs with
        | [] ->
            acc
            |> Ashes.Collection.List.reverse
            |> Ok
        | Job { jobIndex = index } :: rest ->
            if index < 0
            then Error("bad")
            else collect(prefix)(rest)(prefix + Ashes.Text.fromInt(index) :: acc)

let letBound resolve (indices: List(Int)) =
    (let prefix =
        "p" + Ashes.Text.fromInt(Ashes.Collection.List.length(indices))
    in
        if Ashes.Collection.List.length(indices) > 100
        then Error("too many")
        else
            let objects =
                match prepareJobs(resolve)(indices)([]) with
                    | Error(message) -> Error(message)
                    | Ok(jobs) ->
                        if sumJobs(jobs)(0) < 0
                        then Error("negative")
                        else collect(prefix)(jobs)([])
            in
                let noise = churn(1000)([])
                in
                    if Ashes.Collection.List.length(noise) < 0
                    then Error("short")
                    else objects)

let show r =
    match r with
        | Ok(total) -> Ashes.Text.fromInt(total)
        | Error(message) -> message

let parts =
    match []
    |> range(6)
    |> letBound(resolve) with
        | Ok(names) -> Ashes.Text.join(",")(names)
        | Error(message) -> message

Ashes.IO.print(Ashes.Text.fromInt(0
|> usedThunk
|> Ashes.Text.length) + " " + show([]
|> range(40)
|> run(resolve)) + " " + show([]
|> range(40)
|> run(failing)) + " | " + Ashes.Text.fromInt([]
|> range(6)
|> nonTail(resolve)(1)) + " " + Ashes.Text.fromInt([]
|> range(10)
|> nonTail(resolve)(1)) + " | " + parts)
