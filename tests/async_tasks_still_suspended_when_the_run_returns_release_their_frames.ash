// Tasks spawned and still suspended when the outermost run returns: on a sleep, under an awaited
// task, under `all` and `race`, and in a loop. Each frame owns texts, a list and a closure. The
// run returns, the program goes on allocating, and a second run does the same again.
// expect: ok 9 ok 14 fill999 1000 kept-7-tail
import Ashes.IO
import Ashes.Task
import Ashes.Text
let build (n: Int) = Ashes.Text.fromInt(n) + "-tail"

let recursive fill (i: Int) (acc: List(Str)) =
    if i >= 1000
    then acc
    else fill(i + 1)("fill" + Ashes.Text.fromInt(i) :: acc)

let recursive count (xs: List(Str)) (n: Int) =
    match xs with
        | [] -> n
        | _ :: rest -> count(rest)(n + 1)

let first (xs: List(Str)) =
    match xs with
        | [] -> "none"
        | x :: _ -> x

let napping (n: Int) (ms: Int) =
    async(let text = build(n)
    in
        let items = [build(n + 1), build(n + 2)]
        in
            let render =
                given (suffix) -> text + suffix
            in
                match await Ashes.Task.sleep(ms) with
                    | Ok(_u) ->
                        Ashes.Text.byteLength(render("!")) + count(items)(0)
                    | Error(_e) -> -1)

let over (n: Int) (ms: Int) =
    async(let own = build(n * 3)
    in
        match await napping(n)(ms) with
            | Ok(v) -> v + Ashes.Text.byteLength(own)
            | Error(_e) -> -2)

let joined (n: Int) (ms: Int) =
    async(let own = build(n * 5)
    in
        match await Ashes.Task.all([napping(n)(ms), over(n)(ms)]) with
            | Ok(_vs) -> Ashes.Text.byteLength(own)
            | Error(_e) -> -3)

let raced (n: Int) (ms: Int) =
    async(let own = build(n * 7)
    in
        match await Ashes.Task.race([napping(n)(ms), over(n)(ms + 1)]) with
            | Ok(v) -> v + Ashes.Text.byteLength(own)
            | Error(_e) -> -4)

let looping (n: Int) (ms: Int) =
    async(let recursive go (i: Int) (acc: Str) =
        if i <= 0
        then Ashes.Text.byteLength(acc)
        else
            let step = build(i)
            in
                match await Ashes.Task.sleep(ms) with
                    | Ok(_u) -> go(i - 1)(acc + step)
                    | Error(_e) -> -5
    in go(n)(""))

let driver (n: Int) =
    match (let _a =
        60000
        |> napping(n)
        |> Ashes.Task.spawn
    in
        let _b =
            60000
            |> over(n)
            |> Ashes.Task.spawn
        in
            let _c =
                60000
                |> joined(n)
                |> Ashes.Task.spawn
            in
                let _d =
                    60000
                    |> raced(n)
                    |> Ashes.Task.spawn
                in
                    let _e =
                        60000
                        |> looping(n)
                        |> Ashes.Task.spawn
                    in
                        match await napping(n)(2) with
                            | Ok(v) -> v
                            | Error(_e) -> -6)
    |> async
    |> Ashes.Task.run with
        | Ok(v) -> "ok " + Ashes.Text.fromInt(v)
        | Error(_e) -> "err"

let kept = "kept-" + build(7)

let one = driver(1)

let filled = fill(0)([])

let two = driver(111111)

Ashes.IO.print(one + " " + two + " " + first(filled) + " " + Ashes.Text.fromInt(count(fill(0)([]))(0)) + " " + kept)
