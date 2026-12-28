// expect: used! ||1t,6,5,4,3,2,1;1t:6,5,4,3,2,1|1t,6,5,4,3,2,1;1t:6,5,4,3,2,1;6t,11,10,9,8,7,6,5,4,3,2,1;6t:11,10,9,8,7,6,5,4,3,2,1;3t,8,7,6,5,4,3,2,1;3t:8,7,6,5,4,3,2,1;1t,6,5,4,3,2,1;1t:6,5,4,3,2,1#1000#1t,6,5,4,3,2,1;1t:6,5,4,3,2,1;6t,11,10,9,8,7,6,5,4,3,2,1;6t:11,10,9,8,7,6,5,4,3,2,1;3t,8,7,6,5,4,3,2,1;3t:8,7,6,5,4,3,2,1;1t,6,5,4,3,2,1;1t:6,5,4,3,2,1|38|3;0n;0n;14;6t:11,10,9,8,7,6,5,4,3,2,1;6t:11,10,9,8,7,6,5,4,3,2,1;3;5n;5n;5;5;5;11;3t:8,7,6,5,4,3,2,1;3t:8,7,6,5,4,3,2,1;8;7,6,5,4,3,2,1;7,6,5,4,3,2,1;9;1t:6,5,4,3,2,1;1t:6,5,4,3,2,1;3;0n;0n|1657124|152000|2299987
// A let on the way to the self call builds a value from the parts of a handed-over result, and both
// it and the result go onto the arena accumulator. The kept cell is copied into the arena before
// the first such let, so the value built there points at the copy and the slot releases the cell:
// one let, two of which the first binds a part again under its own name, and a list and a closure
// over the whole result.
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

let recursive loopZ i n acc =
    if i == n
    then acc
    else
        let x = viaCapture(i % 7)
        in
            match x with
                | Two(s, js) ->
                    let z = Jobs(s :: js)
                    in loopZ(i + 1)(n)(z :: x :: acc)
                | _ -> loopZ(i + 1)(n)(acc)

let recursive loopChain i n acc =
    if i == n
    then acc
    else
        let x = viaCapture(i % 7)
        in
            match x with
                | Two(s, js) ->
                    let s = s + "+"
                    in
                        let z = Two(s)(js)
                        in
                            let k =
                                []
                                |> burn(50)
                                |> Ashes.Collection.List.length
                            in loopChain(i + k - 49)(n)(z :: z :: acc)
                | Name(s) ->
                    let k = Ashes.Text.byteLength(s)
                    in loopChain(i + k)(n + k - 1)(acc)
                | _ -> loopChain(i + 1)(n)(acc)

let recursive loopWhole i n acc =
    if i == n
    then acc
    else
        let x = viaCapture(i % 7)
        in
            let pair = [x, x]
            in
                let f =
                    Fn(given (v) -> v + weight(x))
                in loopWhole(i + 1)(n)(f :: Ashes.Collection.List.append(pair)(acc))

let afterBurn n =
    (let kept = loopZ(0)(n)([])
    in
        let noise = burn(1000)([])
        in
            showAll(kept) + "#" + Ashes.Text.fromInt(Ashes.Collection.List.length(noise)) + "#" + showAll(kept))

Ashes.IO.print(usedThunk(Unit) + " " + showAll(loopZ(0)(0)([])) + "|" + showAll(loopZ(0)(1)([])) + "|" + showAll(loopZ(0)(2)([])) + "|" + afterBurn(9) + "|" + Ashes.Text.fromInt(total(loopChain(0)(7)([]))(0)) + "|" + showAll(loopWhole(0)(8)([])) + "|" + Ashes.Text.fromInt(total(loopZ(0)(100000)([]))(0)) + "|" + Ashes.Text.fromInt(total(loopChain(0)(20000)([]))(0)) + "|" + Ashes.Text.fromInt(total(loopWhole(0)(100000)([]))(0)))
