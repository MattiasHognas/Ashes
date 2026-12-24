// expect: 1 1 | 3 2 | 10 4 | 463 501 | 27
// A loop that awaits in every round hands on a closure over a part of the list it replaces on the
// same back edge: the head, the rest, or a part a second back edge hands on for several rounds. The
// closure captures a function with captures of its own, or one without. 0, 1, 2 and 25 rounds; one
// loop loses a race and is dropped while it waits, holding such a closure.
import Ashes.Task
import Ashes.IO
import Ashes.Text
let size s =
    ","
    |> Ashes.Text.split(s)
    |> Ashes.Text.join("")
    |> Ashes.Text.byteLength

let tx i = "text" + Ashes.Text.fromInt(i)

let recursive fill n (acc: List(Str)) =
    if n == 0
    then acc
    else fill(n - 1)(tx(n) :: acc)

let churn n =
    Ashes.Collection.List.length(fill(n)([])) - n

let heads (n: Int) (ms: Int) =
    async(let recursive go (i: Int) (sum: Int) (st: List(Str)) (k: Int -> Int) =
        if i == 0
        then sum + k(1)
        else
            match await Ashes.Task.sleep(ms) with
                | Ok(_u) ->
                    match st with
                        | f :: _ ->
                            go(i - 1)(sum + k(i) + churn(50))([tx(i), "x"])(given (j: Int) -> j + size(f))
                        | [] -> go(i - 1)(sum)(["b"])(k)
                | Error(_e) -> -1
    in
        go(n)(0)(["q"])(given (j: Int) -> j))

let rests (n: Int) =
    async(let recursive go (i: Int) (sum: Int) (st: List(Str)) (k: Int -> Int) =
        if i == 0
        then sum + k(1)
        else
            match await Ashes.Task.sleep(0) with
                | Ok(_u) ->
                    match st with
                        | _ :: r ->
                            if i % 5 == 0
                            then
                                go(i - 1)(sum + k(i) + churn(50))([tx(i), tx(i * i), "x"])(given (j: Int) ->
                                    j + Ashes.Text.byteLength(Ashes.Text.join("-")(r)))
                            else go(i - 1)(sum + k(i) + churn(50))([tx(i), tx(i + 1), "x"])(k)
                        | [] -> go(i - 1)(sum)(["b"])(k)
                | Error(_e) -> -1
    in
        go(n)(0)(["q", "rest"])(given (j: Int) -> j))

let shown t =
    match Ashes.Task.run(t) with
        | Ok(n) -> Ashes.Text.fromInt(n)
        | Error(_e) -> "error"

let line n =
    shown(heads(n)(0)) + " " + shown(rests(n))

Ashes.IO.print(line(0) + " | " + line(1) + " | " + line(2) + " | " + line(25) + " | " + shown(Ashes.Task.race([heads(1000)(1), heads(4)(1)])))
