// expect: 1,0,ok,ok|31,31,ok,ok|2683,2683,ok,ok
import Ashes.IO
import Ashes.Task
import Ashes.Text
type Box =
    | Box(Str, List(Int))

let recursive total xs (acc: Int) =
    match xs with
        | [] -> acc
        | x :: rest -> total(rest)(acc + x)

let recursive lengths xs (acc: Int) =
    match xs with
        | [] -> acc
        | x :: rest -> lengths(rest)(acc + Ashes.Text.byteLength(x))

let push (x: Int) xs = x * 2 :: xs

let label (n: Int) = "L" + Ashes.Text.fromInt(n)

let grow box (n: Int) =
    match box with
        | Box(tag, ys) -> Box(tag + label(n))(n :: ys)

let weigh box =
    match box with
        | Box(tag, ys) -> Ashes.Text.byteLength(tag) + total(ys)(0)

let looped (n: Int) (delayMs: Int) =
    async(
        let recursive go (i: Int) acc tags box =
            if i == 0
            then total(acc)(0) + lengths(tags)(0) + weigh(box)
            else
                match await Ashes.Task.sleep(delayMs) with
                    | Error(_e) -> 0
                    | Ok(_u) ->
                        i
                        |> grow(box)
                        |> go(i - 1)(push(i)(acc))(label(i) :: tags)
        in
            []
            |> Box("b")
            |> go(n)([])([])
    )

let orZero result =
    match result with
        | Ok(v) -> v
        | Error(_e) -> 0

let ended n =
    0
    |> looped(n)
    |> Ashes.Task.run
    |> orZero

let raced n =
    [looped(n)(0), looped(n + 50)(1)]
    |> Ashes.Task.race
    |> Ashes.Task.run
    |> orZero

let reaped n =
    match (let _handle =
        0
        |> looped(n)
        |> Ashes.Task.spawn
    in
        match await Ashes.Task.sleep(20) with
            | Ok(_u) -> "ok"
            | Error(_e) -> "err")
    |> async
    |> Ashes.Task.run with
        | Ok(v) -> v
        | Error(_e) -> "err"

let abandoned n =
    (let _never = looped(n)(0)
    in "ok")

let round n =
    Ashes.Text.fromInt(ended(n)) + "," + Ashes.Text.fromInt(raced(n)) + "," + reaped(n) + "," + abandoned(n)

Ashes.IO.print(round(0) + "|" + round(3) + "|" + round(40))
