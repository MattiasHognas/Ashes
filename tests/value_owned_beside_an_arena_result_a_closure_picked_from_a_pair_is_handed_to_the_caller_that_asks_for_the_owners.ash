// expect: 0,4,6,1000523339,2,4,1000;0,2,6,1000523344,4,2,1000;0,4,6,1000523339,2,4,1000;0,4,6,1000523339,2,4,1000;0,4,6,1000601117,2,4,1000
// A function builds a pair of two call results and returns what a closure over the pair picks. One
// element comes back as an arena cell whose owners arrive in a bag, the other as a counted value.
// When the arena one is the result, the counted one goes to the caller with the bag: the first of
// two, the first of two made in the other order, the first of three, a triple naming one value
// twice, and an arena cell around a string of the counted value. Each over 0, 1, 2 and 100,000
// calls, and with two results kept and read after 1,000 allocations.
type R =
    | Name(Str)
    | Jobs(List(Str))
    | Two(Str, List(Str))
    | Fn(Int -> Int)

let recursive churn n acc =
    match n with
        | 0 -> acc
        | _ -> churn(n - 1)(Ashes.Text.fromInt(n) :: acc)

let mk =
    given (v) ->
        let names = churn(2)([])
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

let size a =
    match a with
        | Name(s) -> Ashes.Text.length(s)
        | Jobs(js) -> Ashes.Collection.List.length(js)
        | Two(s, js) -> Ashes.Text.length(s) + Ashes.Collection.List.length(js)
        | Fn(f) -> f(1)

let app f = f(0)

let same r =
    app(given (u) -> r)

let firstOfTwo n =
    (let pair = (mk(n), mk(n + 1))
    in
        app(given (v) ->
            match pair with
                | (a, _) -> a))

let firstOfSwapped n =
    (let pair = (mk(n + 1), mk(n))
    in
        app(given (v) ->
            match pair with
                | (a, _) -> a))

let firstOfThree n =
    (let triple = (mk(n), mk(n + 1), mk(n + 2))
    in
        app(given (v) ->
            match triple with
                | (a, _, _) -> a))

let firstBesideTwice n =
    (let twice = mk(n + 1)
    in
        let triple = (mk(n), twice, twice)
        in
            app(given (v) ->
                match triple with
                    | (a, _, _) -> a))

let aroundPart n =
    (let pair = (mk(n), mk(n + 1))
    in
        app(given (v) ->
            match pair with
                | (_, Two(s, _)) -> Name(s)
                | (a, _) -> a))

let recursive total f n acc =
    match n with
        | 0 -> acc
        | _ ->
            total(f)(n - 1)(acc + size(f(n)))

let kept f =
    (let five = f(5)
    in
        let six = f(6)
        in
            let filler = churn(1000)([])
            in
                Ashes.Text.fromInt(size(five)) + "," + Ashes.Text.fromInt(size(six)) + "," + Ashes.Text.fromInt(Ashes.Collection.List.length(filler)))

let row f =
    Ashes.Text.fromInt(total(f)(0)(0)) + "," + Ashes.Text.fromInt(total(f)(1)(0)) + "," + Ashes.Text.fromInt(total(f)(2)(0)) + "," + Ashes.Text.fromInt(total(f)(100000)(0)) + "," + kept(f)

Ashes.IO.print(row(firstOfTwo) + ";" + row(firstOfSwapped) + ";" + row(firstOfThree) + ";" + row(firstBesideTwice) + ";" + row(aroundPart))
