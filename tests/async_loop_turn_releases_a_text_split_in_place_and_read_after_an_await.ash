// An async `let recursive` loop splits a text it produced in place in each turn and reads the tail
// after an await: as an operand of the next accumulator, as the next accumulator itself, from a
// named text, and as the loop's result in the arm that leaves it. Each turn's text is released at
// the back edge; the tails are read after 1,000 further allocations.
// expect: 0b4;0b3;0b2;0b1;0|b1;b2;b3;b4;|ab22;ab22;ab11;ab11;|b1;00
import Ashes.IO
import Ashes.Task
import Ashes.Text
let label (i: Int) = "ab" + Ashes.Text.fromInt(i) + ";"

let recursive fill (i: Int) (acc: List(Str)) =
    if i >= 1000
    then acc
    else fill(i + 1)("fill" + Ashes.Text.fromInt(i) :: acc)

let recursive count (xs: List(Str)) (n: Int) =
    match xs with
        | [] -> n
        | _ :: rest -> count(rest)(n + 1)

let noise (k: Int) =
    Ashes.Text.fromInt(count(fill(k)([]))(0) - 1000 + k)

let operand (n: Int) =
    async(let recursive go (i: Int) (acc: Str) =
        if i <= 0
        then acc
        else
            match i
            |> label
            |> Ashes.Text.uncons with
                | None -> acc
                | Some((_c, rest)) ->
                    match await Ashes.Task.sleep(0) with
                        | Error(_) -> "error"
                        | Ok(_) -> go(i - 1)(acc + rest + noise(0))
    in go(n)(""))

let successor (n: Int) =
    async(let recursive go (i: Int) (acc: Str) =
        if i <= 0
        then acc
        else
            match Ashes.Text.uncons(label(i) + acc) with
                | None -> acc
                | Some((_c, rest)) ->
                    match await Ashes.Task.sleep(0) with
                        | Error(_) -> "error"
                        | Ok(_) -> go(i - 1)(rest)
    in go(n)(""))

let named (n: Int) =
    async(let recursive go (i: Int) (acc: Str) =
        if i <= 0
        then acc
        else
            let whole = label(i * 11)
            in
                match Ashes.Text.unconsText(whole) with
                    | None -> acc
                    | Some((head, rest)) ->
                        match await Ashes.Task.sleep(0) with
                            | Error(_) -> "error"
                            | Ok(_) -> go(i - 1)(acc + head + rest + whole)
    in go(n)(""))

let leaving (n: Int) =
    async(let recursive go (i: Int) (acc: Str) =
        match Ashes.Text.uncons(label(i) + acc) with
            | None -> acc
            | Some((_c, rest)) ->
                match await Ashes.Task.sleep(0) with
                    | Error(_) -> "error"
                    | Ok(_) ->
                        if i <= 1
                        then rest
                        else go(i - 1)(acc + noise(0))
    in go(n)(""))

let text t =
    match Ashes.Task.run(t) with
        | Ok(s) -> s
        | Error(_) -> "failed"

let a =
    4
    |> operand
    |> text

let b =
    4
    |> successor
    |> text

let c =
    2
    |> named
    |> text

let d =
    3
    |> leaving
    |> text

Ashes.IO.print(noise(0) + a + "|" + b + "|" + c + "|" + d)
