// expect: used! a;1,2;1,2,3;1,2,3|1,2#1000#1,2|8x#1000#8x|a;0x:1;999x:1#1000#a;0x:1;999x:1|1,2;1,2,3#1000#1,2;1,2,3|a;1;1,2#1000#a;1;1,2|1,2;1,2,3;1#1000#1,2;1,2,3;1|3
// A cell of a type with a function field, built over a counted list or text a let binds, replaces a
// loop's parameter, or is shifted through two or three of them. The cell stays in the arena: the
// value it reads is released once no parameter holds the cell, and the last one goes to the caller
// with the cell. Run 0, 1, 2, 9 and 1,000 times, and read after 1,000 further allocations.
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

let recursive replacedDirect i n last =
    if i == n
    then last
    else
        let names = churn(2 + i % 2)([])
        in replacedDirect(i + 1)(n)(Jobs(names))

let recursive textField i n last =
    if i == n
    then last
    else
        let label = Ashes.Text.fromInt(i) + "x"
        in
            let w = Name(label)
            in textField(i + 1)(n)(w)

let recursive bothFields i n last =
    if i == n
    then last
    else
        let label = Ashes.Text.fromInt(i) + "x"
        in
            let names = churn(1 + i % 3)([])
            in
                let w = Two(label)(names)
                in bothFields(i + 1)(n)(w)

let recursive threeDeep i n a b c =
    if i == n
    then [a, b, c]
    else
        let names = churn(1 + i % 3)([])
        in
            let w = Jobs(names)
            in threeDeep(i + 1)(n)(b)(c)(w)

let recursive scalarEnd i n last =
    if i == n
    then weight(last)
    else
        let names = churn(1 + i % 3)([])
        in
            let w = Jobs(names)
            in scalarEnd(i + 1)(n)(w)

let start = Name("a")

let row f = showAll([f(0)(0)(start), f(0)(1)(start), f(0)(2)(start), f(0)(9)(start), f(0)(1000)(start)])

Ashes.IO.print(usedThunk(Unit) + " " + showAll([loopReplaced(0)(0)(start), loopReplaced(0)(1)(start), loopReplaced(0)(2)(start), loopReplaced(0)(1000)(start)]) + "|" + afterBurn([replacedDirect(0)(9)(start)]) + "|" + afterBurn([textField(0)(9)(start)]) + "|" + afterBurn([bothFields(0)(0)(start), bothFields(0)(1)(start), bothFields(0)(1000)(start)]) + "|" + afterBurn(loopShifted(0)(9)(start)(start)) + "|" + afterBurn(threeDeep(0)(2)(start)(start)(start)) + "|" + afterBurn(threeDeep(0)(1000)(start)(start)(start)) + "|" + Ashes.Text.fromInt(scalarEnd(0)(9)(start)))
