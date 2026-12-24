// expect: 1 1 | 3 10 | 10 20 | 463 542 | 138 | 27
// A loop that awaits in every round hands on a list with a text a call made, beside a closure in the
// arena: over the head of the replaced list, or over a text the same round made with the same
// function. The functions called and captured are read out of the task's frame. 0, 1, 2 and 25
// rounds, a loop that hands its closure on in some rounds, and one dropped while it waits.
import Ashes.Task
import Ashes.IO
import Ashes.Text
let size s = Ashes.Text.byteLength(s)

let tx i = "text" + Ashes.Text.fromInt(i)

let heads (n: Int) (ms: Int) =
    async(let recursive go (i: Int) (sum: Int) (st: List(Str)) (k: Int -> Int) =
        if i == 0
        then sum + k(1)
        else
            match await Ashes.Task.sleep(ms) with
                | Ok(_u) ->
                    match st with
                        | f :: _ ->
                            go(i - 1)(sum + k(i))([tx(i), "x"])(given (j: Int) -> j + size(f))
                        | [] -> go(i - 1)(sum)(["b"])(k)
                | Error(_e) -> -1
    in
        go(n)(0)(["q"])(given (j: Int) -> j))

let made (n: Int) (every: Int) =
    async(let recursive go (i: Int) (sum: Int) (st: List(Str)) (k: Int -> Int) =
        if i == 0
        then sum + k(1)
        else
            match await Ashes.Task.sleep(0) with
                | Ok(_u) ->
                    let s = tx(i * 1000)
                    in
                        match st with
                            | _ :: _ ->
                                if i % every == 0
                                then go(i - 1)(sum + k(i))([tx(i), "x"])(k)
                                else
                                    go(i - 1)(sum + k(i))([tx(i), "x"])(given (j: Int) -> j + size(s))
                            | [] ->
                                go(i - 1)(sum)(["b"])(given (j: Int) -> j + size(s) + i)
                | Error(_e) -> -1
    in
        go(n)(0)(["q"])(given (j: Int) -> j))

let shown t =
    match Ashes.Task.run(t) with
        | Ok(n) -> Ashes.Text.fromInt(n)
        | Error(_e) -> "error"

let line n =
    shown(heads(n)(0)) + " " + shown(made(n)(100))

Ashes.IO.print(line(0) + " | " + line(1) + " | " + line(2) + " | " + line(25) + " | " + shown(made(10)(3)) + " | " + shown(Ashes.Task.race([heads(1000)(1), heads(4)(1)])))
