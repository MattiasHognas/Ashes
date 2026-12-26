// expect: used! none||1,2,3#1000#1,2,3|2:1,2/3|1,2,3/18|1,2,3|t:1,2|n|1,2,3|49999:1,2,3/50000|1,2/119995|t:1,2
// A cell over a fresh list, of a type with a function constructor, replaces a loop's parameter each
// iteration. The list an iteration built is released at the next one's back edge, once the parameter
// that held its cell is replaced: bound by a let, built in the argument beside an accumulator, read
// before it is replaced, and replaced by another constructor on each of three branches.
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

let recursive loopLast i n last =
    if i == n
    then show(last)
    else
        let w =
            []
            |> churn(i % 4)
            |> Jobs
        in loopLast(i + 1)(n)(w)

let recursive loopArgument i n last acc =
    if i == n
    then
        show(last) + "/" + Ashes.Text.fromInt(total(acc)(0))
    else
        loopArgument(i + 1)(n)([]
        |> churn(i % 4)
        |> Two(Ashes.Text.fromInt(i)))(Name("q") :: acc)

let recursive loopRead i n last sum =
    if i == n
    then show(last) + "/" + Ashes.Text.fromInt(sum)
    else
        let before = weight(last)
        in
            let w =
                []
                |> churn(1 + i % 3)
                |> Jobs
            in
                let noise = burn(20)([])
                in loopRead(i + Ashes.Collection.List.length(noise) - 19)(n)(w)(sum + before + weight(last) + weight(w))

let recursive loopBranches i n last =
    if i == n
    then show(last)
    else
        if i % 3 == 0
        then
            let w =
                []
                |> churn(3)
                |> Jobs
            in loopBranches(i + 1)(n)(w)
        else
            if i % 3 == 1
            then
                let w =
                    []
                    |> churn(2)
                    |> Two("t")
                in loopBranches(i + 1)(n)(w)
            else loopBranches(i + 1)(n)(Name("n"))

let afterBurn n =
    (let first = loopLast(0)(n)(Name("a"))
    in
        let noise = burn(1000)([])
        in
            first + "#" + Ashes.Text.fromInt(Ashes.Collection.List.length(noise)) + "#" + first)

Ashes.IO.print(usedThunk(Unit) + " " + loopLast(0)(0)(Name("none")) + "|" + loopLast(0)(1)(Name("none")) + "|" + afterBurn(4) + "|" + loopArgument(0)(3)(Name("a"))([]) + "|" + loopRead(0)(3)(Name("abc"))(0) + "|" + loopBranches(0)(1)(Name("a")) + "|" + loopBranches(0)(2)(Name("a")) + "|" + loopBranches(0)(3)(Name("a")) + "|" + loopLast(0)(100000)(Name("none")) + "|" + loopArgument(0)(50000)(Name("a"))([]) + "|" + loopRead(0)(20000)(Name("a"))(0) + "|" + loopBranches(0)(50000)(Name("a")))
