// expect: used!0t0#t101/t102#t102#t102#t1/t2#t102|0t1/t2#t102#t10#t104#t2#lit|0t2#lit#t104#t105/t106#t3/t4#t104|0t2#t104#t105/t106#t106#t4#t105/t106|
// A function answers with a part read out of what a callee answered with: the head or the second
// element of its list, the content of its option, an element of its pair; the other arm answers
// with the parameter, a literal or a call. The type has a constructor holding a function and a
// counted one beside it.
// Beside a stored declining thunk the callee hands its owners over, and they were released behind
// a counted result that was a cell they own: the function returned a freed cell. The part is
// copied into the arena before the owners go on.
let thunk f x =
    given (_u) -> f(x)

let storedThunks =
    [thunk(given (s: Str) -> s + "!")("used"), thunk(given (s: Str) -> s + "?")("kept")]

let usedThunk =
    match storedThunks with
        | t :: _ -> t
        | [] ->
            thunk(given (s: Str) -> s + "?")("none")

type Hold =
    | Ls(List(Str), Int -> Str)
    | Plain(Str)

let tx i = "t" + Ashes.Text.fromInt(i)

let mk i =
    match i % 2 with
        | 1 ->
            Ls([tx(i)])(given (k: Int) -> tx(k + i))
        | _ ->
            i
            |> tx
            |> Plain

let show v =
    match v with
        | Ls(js, g) -> Ashes.Text.join(",")(js) + "/" + g(1)
        | Plain(s) -> s

let mks i =
    if i % 4 == 3
    then []
    else [mk(i), mk(i + 100)]

let op i =
    if i % 4 == 3
    then None
    else
        i + 100
        |> mk
        |> Some

let pr i = (tx(i), mk(i + 100))

let head i (st: Hold) =
    match mks(i) with
        | x :: _ -> x
        | [] -> st

let second i (st: Hold) =
    match mks(i) with
        | _ :: y :: _ -> y
        | _ -> Plain("lit")

let content i (st: Hold) =
    match op(i) with
        | Some(x) -> x
        | None -> mk(i + 7)

let part i (st: Hold) =
    if i % 4 == 3
    then st
    else
        match pr(i) with
            | (_, b) -> b

let recursive loop step i n st =
    if i == n
    then st
    else
        st
        |> step(i)
        |> loop(step)(i + 1)(n)

let walk step n =
    900 + n
    |> mk
    |> loop(step)(0)(n)

let recursive churn i acc =
    if i == 0
    then acc
    else churn(i - 1)(acc + Ashes.Text.byteLength(tx(i) + "x"))

let recursive rounds k acc =
    if k == 0
    then acc
    else
        let kept =
            [walk(head)(k), walk(second)(k + 1), walk(content)(k + 2), walk(part)(k + 3), k
            |> mk
            |> head(k), k + 1
            |> mk
            |> second(k + 1)]
        in
            let c = churn(1000)(0)
            in
                rounds(k - 1)(Ashes.Text.fromInt(c % 7) + Ashes.Text.join("#")(Ashes.Collection.List.map(show)(kept)) + "|" + acc)

Ashes.IO.print(usedThunk(Unit) + rounds(Ashes.Text.byteLength(Ashes.Text.join("")(Ashes.IO.args)) + 4)(""))
