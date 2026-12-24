// An async body written in a loop that waits reads the loop's state: a text, a record, a list, a tuple
// and a variant that the next round replaces. Awaited, the task counted them as its own and released
// them when it ended, before the loop did; forked or spawned, it keeps them for itself.
// expect: t j  p dot|t3 j3 3, t 3j|t32 j32 2,3, t33, 2j3|Ok t321j321|t j  p dot|t3 j3 3, t 3j|t32 j32 2,3, t33, 2j3|Ok t321j321|t j  p dot|t3 j3 3, t 3j|t32 j32 2,3, t33, 2j3|Ok t321j321|end
import Ashes.IO
import Ashes.Task
import Ashes.Text
type Job =
    | id: Int
    | name: Str

type Shape =
    | Dot
    | Named(Str, Job)

let say text = Ashes.IO.write(text + "|")

let recursive joined xs =
    match xs with
        | [] -> ""
        | x :: rest -> x + "," + joined(rest)

let shown s =
    match s with
        | Dot -> "dot"
        | Named(a, j) -> a + j.name

// the state of a loop that waits, read by a task written inside the loop
let awaitedTask =
    async(let recursive loop i text job names pair shape =
        match await Ashes.Task.sleep(0) with
            | Error(_) -> ""
            | Ok(_) ->
                if i == 0
                then text + job.name
                else
                    let _e =
                        await async(match await Ashes.Task.sleep(1) with
                            | Error(_) -> 0
                            | Ok(_) ->
                                let _p =
                                    say(text + " " + job.name + " " + joined(names) + " " + (match pair with
                                        | (a, bs) -> a + joined(bs)) + " " + shown(shape))
                                in 1)
                    in
                        let digit = Ashes.Text.fromInt(i)
                        in
                            job
                            |> Named(digit)
                            |> loop(i - 1)(text + digit)(Job(id = i, name = job.name + digit))(digit :: names)((text, names))
    in
        let last = loop(3)("t")(Job(id = 0, name = "j"))([])(("p", []))(Dot)
        in
            match await Ashes.Task.sleep(200) with
                | Error(_) -> "no"
                | Ok(_) -> last)

let forkedTask =
    async(let recursive loop i text job names pair shape =
        match await Ashes.Task.sleep(0) with
            | Error(_) -> ""
            | Ok(_) ->
                if i == 0
                then text + job.name
                else
                    let _e =
                        await Ashes.Task.fork(async(match await Ashes.Task.sleep((4 - i) * 30) with
                            | Error(_) -> 0
                            | Ok(_) ->
                                let _p =
                                    say(text + " " + job.name + " " + joined(names) + " " + (match pair with
                                        | (a, bs) -> a + joined(bs)) + " " + shown(shape))
                                in 1))
                    in
                        let digit = Ashes.Text.fromInt(i)
                        in
                            job
                            |> Named(digit)
                            |> loop(i - 1)(text + digit)(Job(id = i, name = job.name + digit))(digit :: names)((text, names))
    in
        let last = loop(3)("t")(Job(id = 0, name = "j"))([])(("p", []))(Dot)
        in
            match await Ashes.Task.sleep(200) with
                | Error(_) -> "no"
                | Ok(_) -> last)

let spawnedTask =
    async(let recursive loop i text job names pair shape =
        match await Ashes.Task.sleep(0) with
            | Error(_) -> ""
            | Ok(_) ->
                if i == 0
                then text + job.name
                else
                    let _e =
                        (match await Ashes.Task.sleep((4 - i) * 30) with
                            | Error(_) -> 0
                            | Ok(_) ->
                                let _p =
                                    say(text + " " + job.name + " " + joined(names) + " " + (match pair with
                                        | (a, bs) -> a + joined(bs)) + " " + shown(shape))
                                in 1)
                        |> async
                        |> Ashes.Task.spawn
                    in
                        let digit = Ashes.Text.fromInt(i)
                        in
                            job
                            |> Named(digit)
                            |> loop(i - 1)(text + digit)(Job(id = i, name = job.name + digit))(digit :: names)((text, names))
    in
        let last = loop(3)("t")(Job(id = 0, name = "j"))([])(("p", []))(Dot)
        in
            match await Ashes.Task.sleep(200) with
                | Error(_) -> "no"
                | Ok(_) -> last)

let run t =
    say(match Ashes.Task.run(t) with
        | Ok(m) -> "Ok " + m
        | Error(m) -> "Error " + m)

let _awaited = run(awaitedTask)

let _forked = run(forkedTask)

let _spawned = run(spawnedTask)

Ashes.IO.print("end")
