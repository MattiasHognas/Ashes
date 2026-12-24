// expect: 1 1 2 | 3 2 8 | 7 7 11 | 651 542 356 | 21
// A loop that awaits in every round hands on a closure literal over the round's number, beside a
// list, a text or nothing else the loop owns. Such a loop owns no closure it hands on, so the
// literal is no counted value. 0, 1, 2 and 25 rounds, one that hands the closure on in some rounds,
// one that keeps every closure, and one dropped while it waits.
import Ashes.Task
import Ashes.IO
import Ashes.Text
let tx i = "text" + Ashes.Text.fromInt(i)

let lists (n: Int) (ms: Int) =
    async(let recursive go (i: Int) (sum: Int) (st: List(Str)) (k: Int -> Int) =
        if i == 0
        then sum + k(1)
        else
            match await Ashes.Task.sleep(ms) with
                | Ok(_u) ->
                    match st with
                        | _ :: _ ->
                            go(i - 1)(sum + k(i))([tx(i), "x"])(given (j: Int) -> j + i)
                        | [] -> go(i - 1)(sum)(["b"])(k)
                | Error(_e) -> -1
    in
        go(n)(0)(["q"])(given (j: Int) -> j))

let numbers (n: Int) =
    async(let recursive go (i: Int) (sum: Int) (k: Int -> Int) =
        if i == 0
        then sum + k(1)
        else
            match await Ashes.Task.sleep(0) with
                | Ok(_u) ->
                    if i % 3 == 0
                    then go(i - 1)(sum + k(i))(k)
                    else
                        go(i - 1)(sum + k(i))(given (j: Int) -> j * sum + i)
                | Error(_e) -> -1
    in
        go(n)(0)(given (j: Int) -> j))

let recursive total fs (acc: Int) =
    match fs with
        | [] -> acc
        | f :: rest -> total(rest)(acc + f(1))

let kept (n: Int) =
    async(let recursive go (i: Int) (acc: List(Int -> Int)) (last: Str) (k: Int -> Int) =
        if i == 0
        then
            last
            |> Ashes.Text.byteLength
            |> total(k :: acc)
        else
            match await Ashes.Task.sleep(0) with
                | Ok(_u) ->
                    go(i - 1)(k :: acc)(tx(i))(given (j: Int) -> j + i)
                | Error(_e) -> -1
    in
        go(n)([])("q")(given (j: Int) -> j))

let shown t =
    match Ashes.Task.run(t) with
        | Ok(n) -> Ashes.Text.fromInt(n)
        | Error(_e) -> "error"

let line n =
    shown(lists(n)(0)) + " " + shown(numbers(n % 9)) + " " + shown(kept(n))

Ashes.IO.print(line(0) + " | " + line(1) + " | " + line(2) + " | " + line(25) + " | " + shown(Ashes.Task.race([lists(1000)(1), lists(4)(1)])))
