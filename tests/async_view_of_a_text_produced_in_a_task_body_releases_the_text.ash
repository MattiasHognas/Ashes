// A task body splits a text it produced in place (`match Ashes.Text.uncons(label(n)) with ...`)
// and reads the tail after an await, hands it back as the task's result, keeps the option across
// an await, and passes it to a function: the text is released, the tail read after 1,000
// allocations.
// expect: b1;0|0b2;|0b3;|b4;0|0b5;|0b6;|b1;b2;b3;b4;b5;b6;b7;b8;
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

let tailOf p =
    match p with
        | None -> "none"
        | Some((_c, rest)) -> rest

let armTail (n: Int) =
    async(let u =
        match n
        |> label
        |> Ashes.Text.uncons with
            | None -> "none"
            | Some((_c, rest)) -> rest
    in
        match await Ashes.Task.all([async n]) with
            | Error(_) -> "error"
            | Ok(_) -> u + noise(0))

let heldOption (n: Int) =
    async(let p =
        n
        |> label
        |> Ashes.Text.uncons
    in
        match await Ashes.Task.all([async n]) with
            | Error(_) -> "error"
            | Ok(_) -> noise(0) + tailOf(p))

let matchAcross (n: Int) =
    async(match n
    |> label
    |> Ashes.Text.uncons with
        | None -> "none"
        | Some((_c, rest)) ->
            match await Ashes.Task.all([async n]) with
                | Error(_) -> "error"
                | Ok(_) -> noise(0) + rest)

let viewOut (n: Int) =
    async(match n
    |> label
    |> Ashes.Text.uncons with
        | None -> "none"
        | Some((_c, rest)) ->
            match await Ashes.Task.all([async n]) with
                | Error(_) -> "error"
                | Ok(_) -> rest)

let optionOut (n: Int) =
    async(match await Ashes.Task.all([async n]) with
        | Error(_) -> None
        | Ok(_) ->
            n
            |> label
            |> Ashes.Text.uncons)

let argument (n: Int) =
    async(match await Ashes.Task.all([async n]) with
        | Error(_) -> "error"
        | Ok(_) ->
            let t =
                n
                |> label
                |> Ashes.Text.uncons
                |> tailOf
            in
                match await Ashes.Task.all([async n]) with
                    | Error(_) -> "error"
                    | Ok(_) -> noise(0) + t)

let loopedView (n: Int) =
    async(let recursive go (i: Int) (acc: Str) =
        if i <= 0
        then acc
        else
            match Ashes.Text.uncons(label(i) + acc) with
                | None -> acc
                | Some((_c, rest)) ->
                    match await Ashes.Task.all([async i]) with
                        | Error(_) -> "error"
                        | Ok(_) -> go(i - 1)(rest)
    in go(n)(""))

let text (t: Task(Str, Str)) =
    match Ashes.Task.run(t) with
        | Ok(s) -> s
        | Error(_) -> "failed"

let option t =
    match Ashes.Task.run(t) with
        | Ok(p) -> noise(0) + tailOf(p)
        | Error(_) -> "failed"

Ashes.IO.print(text(armTail(1)) + "|" + text(heldOption(2)) + "|" + text(matchAcross(3)) + "|" + text(viewOut(4)) + noise(0) + "|" + option(optionOut(5)) + "|" + text(argument(6)) + "|" + text(loopedView(8)))
