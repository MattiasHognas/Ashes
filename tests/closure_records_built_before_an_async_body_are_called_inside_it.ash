// expect: 2990 18893
// A task coroutine closure is never a value of a source function type: a program with an async body
// still copies its closures of admitted types into reference-counted data with their captures, so a
// list of closure records built by a loop is read correctly inside the body after an await
type Pair =
    | first: Int -> Int
    | second: Int -> Int

let recursive words (n: Int) (acc: List(Str)) =
    if n == 0
    then acc
    else words(n - 1)("w" + Ashes.Text.fromInt(n) :: acc)

let recursive total (xs: List(Str)) (t: Int) =
    match xs with
        | [] -> t
        | x :: rest -> total(rest)(t + Ashes.Text.byteLength(x))

let pair (n: Int) =
    (let ws = words(n)([])
    in
        let s = "s" + Ashes.Text.fromInt(n)
        in
            Pair(first = given (k: Int) -> k + total(ws)(0), second = given (k: Int) -> k + Ashes.Text.byteLength(s)))

let recursive build (n: Int) (acc: List(Pair)) =
    if n == 0
    then acc
    else build(n - 1)(pair(n % 9 + 1) :: acc)

let recursive noise (n: Int) (acc: Int) =
    if n == 0
    then acc
    else noise(n - 1)(acc + Ashes.Text.byteLength(Ashes.Text.fromInt(n) + "zzzzzzzzzzzzzzzz"))

let recursive apply (ps: List(Pair)) (t: Int) =
    match ps with
        | [] -> t
        | p :: rest -> apply(rest)(t + p.first(1) + p.second(2))

let ps = build(200)([])

let spent = noise(1000)(0)

match (let slept = await Ashes.Task.sleep(0)
in
    Ashes.Text.fromInt(apply(ps)(0)) + " " + Ashes.Text.fromInt(spent))
|> async
|> Ashes.Task.run with
    | Ok(v) -> Ashes.IO.print(v)
    | Error(_e) -> Ashes.IO.print("error")
