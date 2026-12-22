// expect: 1 7 1000 | 825 1000 | 15 55 15
// The match on a call returning `Ok(reverse(acc))` in an arena cell cannot release the list at its end
// when its result may hold it: an arm returning an element of the list, or a closure over it, and a
// callee whose other `Ok` wraps a list it borrowed. The caller asks for the whole result instead and
// owns the cell the callee hands over until its own result is copied. Each is read after 1,000
// further allocations.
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

let firstJob (jobs: List(Job)) =
    match jobs with
        | [] -> None
        | job :: _rest -> Some(job)

let first resolve (indices: List(Int)) =
    if Ashes.Collection.List.length(indices) > 100
    then Error("too many")
    else
        match prepareJobs(resolve)(indices)([]) with
            | Error(message) -> Error(message)
            | Ok(jobs) ->
                jobs
                |> firstJob
                |> Ok

let later resolve (indices: List(Int)) =
    if Ashes.Collection.List.length(indices) > 100
    then Error("too many")
    else
        match prepareJobs(resolve)(indices)([]) with
            | Error(message) -> Error(message)
            | Ok(jobs) ->
                Ok(given (start) -> sumJobs(jobs)(start))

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

let either resolve (mine: List(Job)) (indices: List(Int)) =
    if Ashes.Collection.List.length(indices) > 100
    then Error("too many")
    else
        match prepareOr(resolve)(mine)(indices)([]) with
            | Error(message) -> Error(message)
            | Ok(jobs) ->
                0
                |> sumJobs(jobs)
                |> Ok

let show r =
    match r with
        | Ok(total) -> Ashes.Text.fromInt(total)
        | Error(message) -> message

let keptFirst =
    []
    |> range(40)
    |> first(resolve)

let keptLater =
    []
    |> range(40)
    |> later(resolve)

let mine =
    match prepareJobs(resolve)(range(5)([]))([]) with
        | Ok(jobs) -> jobs
        | Error(_message) -> []

let borrowed =
    []
    |> range(40)
    |> either(resolve)(mine)
    |> show

let built =
    []
    |> range(10)
    |> either(resolve)(mine)
    |> show

let noise = churn(1000)([])

let count =
    noise
    |> Ashes.Collection.List.length
    |> Ashes.Text.fromInt

let firstText =
    match keptFirst with
        | Ok(Some(Job { jobIndex = index, jobPid = pid })) -> Ashes.Text.fromInt(index) + " " + Ashes.Text.fromInt(pid)
        | Ok(None) -> "none"
        | Error(message) -> message

let laterText =
    match keptLater with
        | Ok(total) ->
            5
            |> total
            |> Ashes.Text.fromInt
        | Error(message) -> message

Ashes.IO.print(firstText + " " + count + " | " + laterText + " " + count + " | " + borrowed + " " + built + " " + Ashes.Text.fromInt(sumJobs(mine)(0)))
