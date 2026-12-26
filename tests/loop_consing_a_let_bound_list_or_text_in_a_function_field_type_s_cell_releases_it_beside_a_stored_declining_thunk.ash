// expect: used! |1,2|1,2,3;1,2#1000#1,2,3;1,2|2l:1,2;kept:1,2;2l;1+2;1l:1,2;kept:1,2;1l;1+2;0l:1,2;kept:1,2;0l;1+2#1000#2l:1,2;kept:1,2;2l;1+2;1l:1,2;kept:1,2;1l;1+2;0l:1,2;kept:1,2;0l;1+2|1,2;1,2;1,2;kept:1,2;1,2;1,2;1,2#1000#1,2;1,2;1,2;kept:1,2;1,2;1,2;1,2|1;1#1000#1;1|200000|517780|200000|50000
// A let binds a fresh list or a text, and the self call puts it onto the arena accumulator inside a
// cell of a type with a function constructor. The let's own reference is released at the back edge;
// the cell's was not, so the cell takes an arena copy: one read, several reads in one iteration, a
// cell bound by a let of its own before two branches, and a text answered by a call.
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

let recursive loopNames i n acc =
    if i == n
    then acc
    else
        let names = churn(2 + i % 2)([])
        in loopNames(i + 1)(n)(Jobs(names) :: acc)

let recursive loopTwice i n acc =
    if i == n
    then acc
    else
        let names = churn(2)([])
        in
            let label = Ashes.Text.fromInt(i) + "l"
            in
                loopTwice(i + Ashes.Collection.List.length(names) - 1)(n)(Two(label)(names) :: keep(Jobs(names)) :: Name(label) :: Name(Ashes.Text.join("+")(names)) :: acc)

let recursive loopCell i n acc =
    if i == n
    then acc
    else
        let names = churn(2)([])
        in
            let w = Jobs(names)
            in
                let label = show(w)
                in
                    if i % 2 == 0
                    then loopCell(i + 1)(n)(w :: Name(label) :: acc)
                    else loopCell(i + 1)(n)(Name(label) :: keep(w) :: w :: acc)

let recursive loopFirst i n acc =
    if i == n
    then acc
    else
        let first =
            []
            |> churn(2)
            |> Jobs
            |> firstOf
        in loopFirst(i + 1)(n)(Name(first) :: acc)

let afterBurn xs =
    (let noise = burn(1000)([])
    in
        showAll(xs) + "#" + Ashes.Text.fromInt(Ashes.Collection.List.length(noise)) + "#" + showAll(xs))

Ashes.IO.print(usedThunk(Unit) + " " + showAll(loopNames(0)(0)([])) + "|" + showAll(loopNames(0)(1)([])) + "|" + afterBurn(loopNames(0)(2)([])) + "|" + afterBurn(loopTwice(0)(3)([])) + "|" + afterBurn(loopCell(0)(3)([])) + "|" + afterBurn(loopFirst(0)(2)([])) + "|" + Ashes.Text.fromInt(total(loopNames(0)(50000)([]))(0)) + "|" + Ashes.Text.fromInt(total(loopTwice(0)(20000)([]))(0)) + "|" + Ashes.Text.fromInt(total(loopCell(0)(20000)([]))(0)) + "|" + Ashes.Text.fromInt(total(loopFirst(0)(50000)([]))(0)))
