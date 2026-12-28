// expect: 3,v1,2,0,a|13,v1,12,0,a|203,v1,202,0,a/2,a,3|12,a,13|202,a,203
import Ashes.IO
import Ashes.Task
import Ashes.Text
let recursive build (n: Int) (values: List(Str)) =
    if n <= 0
    then values
    else build(n - 1)("v" + Ashes.Text.fromInt(n) :: values)

let recursive count xs (acc: Int) =
    match xs with
        | [] -> acc
        | _ :: rest -> count(rest)(acc + 1)

let pair (n: Int) = (build(n)([]), "a" + Ashes.Text.fromInt(n - n))

let size (n: Int) =
    async(match build(n)([]) with
        | [] -> 0
        | _ :: rest -> 1 + count(rest)(0))

let first (n: Int) =
    async(match build(n)([]) with
        | [] -> "none"
        | head :: _ -> head)

let tail (n: Int) =
    async(match build(n)([]) with
        | [] -> []
        | _ :: rest -> rest)

let nested (n: Int) =
    async(match build(n)([]) with
        | [] -> 1
        | _ :: _ ->
            match build(n - n)([]) with
                | [] -> 0
                | _ :: _ -> 2)

let second (n: Int) =
    async(match pair(n) with
        | (_, text) -> Ashes.Text.substring(text)(0)(1))

let boundTail (n: Int) =
    async(let bound = build(n)([])
    in
        match bound with
            | [] -> []
            | _ :: rest -> rest)

let boundSecond (n: Int) =
    async(let bound = pair(n)
    in
        match bound with
            | (_, text) -> Ashes.Text.substring(text)(0)(1))

let passed (n: Int) =
    0
    |> count(build(n)([]))
    |> async

let ran task fallback =
    match Ashes.Task.run(task) with
        | Ok(v) -> v
        | Error(_) -> fallback

let more (n: Int) =
    Ashes.Text.fromInt(count(ran(boundTail(n))([]))(0)) + "," + ran(boundSecond(n))("failed") + "," + Ashes.Text.fromInt(ran(passed(n))(-1))

let round (n: Int) =
    Ashes.Text.fromInt(ran(size(n))(-1)) + "," + ran(first(n))("failed") + "," + Ashes.Text.fromInt(count(ran(tail(n))([]))(0)) + "," + Ashes.Text.fromInt(ran(nested(n))(-1)) + "," + ran(second(n))("failed")

Ashes.IO.print(round(3) + "|" + round(13) + "|" + round(203) + "/" + more(3) + "|" + more(13) + "|" + more(203))
