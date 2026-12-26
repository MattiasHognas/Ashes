// expect: used! |1,2|1,2,3;1,2;1,2,3;1,2#1000#1,2,3;1,2;1,2,3;1,2|3:1,2;3:1,2;3:1,2;2:1,2;2:1,2;1:1,2;1:1,2;1:1,2;0:1,2;0:1,2#1000#3:1,2;3:1,2;3:1,2;2:1,2;2:1,2;1:1,2;1:1,2;1:1,2;0:1,2;0:1,2|1,2,3#1000#1,2,3|1;1,2#1000#1;1,2|4000|17225
// A let binds a fresh list, a second let a cell over it, and the self call hands the cell on: onto
// an accumulator, on two branches, in place of a parameter, and shifted to a second parameter. The
// reference kept for the list beside the cell was released at the next back edge while the loop
// still held the cell (a crash). It is released only once no parameter may hold the cell.
// Beside a stored declining thunk.
let thunk f x =
    given (_u) -> f(x)

let storedThunks =
    [thunk(given (s: Str) -> s + "!")("used"), thunk(given (s: Str) -> s + "?")("kept")]

let usedThunk =
    match storedThunks with
        | t :: _ -> t
        | [] ->
            thunk(given (s: Str) -> s + "?")("none")

type R =
    | Name(Str)
    | Jobs(List(Str))
    | Two(Str, List(Str))
    | Fn(Int -> Int)

let recursive churn n acc =
    match n with
        | 0 -> acc
        | _ -> churn(n - 1)(Ashes.Text.fromInt(n) :: acc)

let recursive burn n acc =
    if n == 0
    then acc
    else burn(n - 1)(Ashes.Text.fromInt(n) :: acc)

let mk =
    given (v) ->
        let names = churn(5 + v)([])
        in
            match v % 5 with
                | 0 -> Name(Ashes.Text.fromInt(v) + "n")
                | 2 ->
                    names
                    |> Ashes.Collection.List.reverse
                    |> Jobs
                | 4 ->
                    Fn(given (x) -> x + v)
                | _ ->
                    names
                    |> Ashes.Collection.List.reverse
                    |> Two(Ashes.Text.fromInt(v) + "t")

let show a =
    match a with
        | Name(s) -> s
        | Jobs(js) -> Ashes.Text.join(",")(js)
        | Two(s, js) -> s + ":" + Ashes.Text.join(",")(js)
        | Fn(f) ->
            1
            |> f
            |> Ashes.Text.fromInt

let weight a =
    match a with
        | Name(s) -> Ashes.Text.byteLength(s)
        | Jobs(js) -> Ashes.Collection.List.length(js)
        | Two(s, js) -> Ashes.Text.byteLength(s) + Ashes.Collection.List.length(js)
        | Fn(f) -> f(0)

let app f = f(0)

let captureInResult n =
    Fn(given (x) ->
        x + weight(mk(n)))

let viaCapture n =
    (let r = mk(n)
    in
        let f =
            given (v) -> r
        in app(f))

let showAll xs =
    xs
    |> Ashes.Collection.List.map(show)
    |> Ashes.Text.join(";")

let recursive total xs acc =
    match xs with
        | [] -> acc
        | x :: rest ->
            total(rest)(acc + Ashes.Text.byteLength(show(x)))

let keep r =
    match r with
        | Jobs(js) -> Two("kept")(js)
        | other -> other

let pick k a b =
    if k % 2 == 0
    then a
    else b

let firstOf r =
    match r with
        | Jobs(h :: _) -> h
        | _ -> "-"

let recursive loopCell i n acc =
    if i == n
    then acc
    else
        let names = churn(2 + i % 2)([])
        in
            let w = Jobs(names)
            in loopCell(i + 1)(n)(w :: acc)

let recursive loopBranches i n acc =
    if i == n
    then acc
    else
        let names = churn(2)([])
        in
            let w =
                Two(Ashes.Text.fromInt(i))(names)
            in
                let label = show(w)
                in
                    if i % 2 == 0
                    then loopBranches(i + 1)(n)(w :: Name(label) :: acc)
                    else loopBranches(i + 1)(n)(Name(label) :: keep(w) :: w :: acc)

let recursive loopReplaced i n last =
    if i == n
    then last
    else
        let names = churn(2 + i % 2)([])
        in
            let w = Jobs(names)
            in loopReplaced(i + 1)(n)(w)

let recursive loopShifted i n older last =
    if i == n
    then [older, last]
    else
        let names = churn(1 + i % 3)([])
        in
            let w = Jobs(names)
            in loopShifted(i + 1)(n)(last)(w)

let afterBurn xs =
    (let noise = burn(1000)([])
    in
        showAll(xs) + "#" + Ashes.Text.fromInt(Ashes.Collection.List.length(noise)) + "#" + showAll(xs))

Ashes.IO.print(usedThunk(Unit) + " " + showAll(loopCell(0)(0)([])) + "|" + showAll(loopCell(0)(1)([])) + "|" + afterBurn(loopCell(0)(4)([])) + "|" + afterBurn(loopBranches(0)(4)([])) + "|" + afterBurn([loopReplaced(0)(4)(Name("a"))]) + "|" + afterBurn(loopShifted(0)(5)(Name("a"))(Name("b"))) + "|" + Ashes.Text.fromInt(total(loopCell(0)(1000)([]))(0)) + "|" + Ashes.Text.fromInt(total(loopBranches(0)(1000)([]))(0)))
