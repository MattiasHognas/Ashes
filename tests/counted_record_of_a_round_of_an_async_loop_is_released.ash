// A counted record or tuple a round of an async loop binds, and an arena record over the loop's text: read
// in the round, read behind an await, handed on, and in a loop that is given up while it waits.
// expect: 6|21|6|30|r1noise1,r2noise1,noise2,noise1,noise2,noise3,
import Ashes.IO
import Ashes.Task
import Ashes.Text
type Job =
    | work: Int
    | title: Str

type Started =
    | task: Task(Str, Int)
    | name: Str

let recursive joined xs =
    match xs with
        | [] -> ""
        | x :: rest -> x + "," + joined(rest)

let recursive fill n acc =
    if n == 0
    then acc
    else fill(n - 1)("noise" + Ashes.Text.fromInt(n) :: acc)

let run t =
    Ashes.IO.write(match Ashes.Task.run(t) with
        | Ok(n) -> Ashes.Text.fromInt(n) + "|"
        | Error(_) -> "error|")

let first =
    (let recursive records i text sum =
        match await Ashes.Task.sleep(0) with
            | Error(_) -> 0
            | Ok(_) ->
                if i == 0
                then sum
                else
                    let job = Job(work = i, title = text)
                    in records(i - 1)(text + "+")(sum + job.work)
    in records(3)("four")(0))
    |> async
    |> run

let second =
    (let recursive tuples i text sum =
        match await Ashes.Task.sleep(0) with
            | Error(_) -> 0
            | Ok(_) ->
                if i == 0
                then sum
                else
                    let job = (i, text)
                    in
                        match job with
                            | (a, b) -> tuples(i - 1)(text + "+")(sum + a + Ashes.Text.byteLength(b))
    in tuples(3)("four")(0))
    |> async
    |> run

let third =
    (let recursive holders i text sum =
        match await Ashes.Task.sleep(0) with
            | Error(_) -> 0
            | Ok(_) ->
                if i == 0
                then sum
                else
                    let job = Started(task = Ashes.Task.sleep(0), name = text)
                    in holders(i - 1)(text + "+")(sum + i)
    in holders(3)("four")(0))
    |> async
    |> run

let slow i =
    async(let recursive loop j names sum =
        match await Ashes.Task.sleep(1) with
            | Error(_) -> 0
            | Ok(_) ->
                if j == 0
                then sum
                else
                    let job = Job(work = j, title = joined(names))
                    in
                        let pair = (names, job.title + "p")
                        in
                            match await Ashes.Task.sleep(1) with
                                | Error(_) -> 0
                                | Ok(_) ->
                                    match pair with
                                        | (ys, s) -> loop(j - 1)("n" + Ashes.Text.fromInt(j) :: ys)(sum + Ashes.Text.byteLength(s) + job.work)
    in
        loop(i)(fill(3)([]))(0))

let quick n =
    async(match await Ashes.Task.sleep(n) with
        | Error(_) -> 0
        | Ok(_) -> n)

let race n =
    match [slow(100), quick(n)]
    |> Ashes.Task.race
    |> Ashes.Task.run with
        | Ok(m) -> m
        | Error(_) -> -1

let fourth = Ashes.IO.write(Ashes.Text.fromInt(race(1) + race(2) + race(3) + race(5) + race(8) + race(11)) + "|")

Ashes.IO.print(match (let recursive loop i recs =
    match await Ashes.Task.sleep(0) with
        | Error(_) -> recs
        | Ok(_) ->
            if i == 0
            then recs
            else
                let r = Job(title = "r" + Ashes.Text.fromInt(i), work = i)
                in
                    let q = (r, fill(i)([]))
                    in
                        match await Ashes.Task.sleep(0) with
                            | Error(_) -> recs
                            | Ok(_) -> loop(i - 1)(q :: recs)
in
    let n = loop(2)([])
    in
        let z = fill(3)([])
        in
            let recursive all xs =
                match xs with
                    | [] -> ""
                    | (r, ys) :: rest -> r.title + joined(ys) + all(rest)
            in all(n) + joined(z))
|> async
|> Ashes.Task.run with
    | Ok(m) -> m
    | Error(m) -> "Error " + m)
