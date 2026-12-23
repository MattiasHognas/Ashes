// expect: 0,2,6,688895,4,2,1000;0,4,6,688900,2,4,1000;0,2,6,688895,4,2,1000;0,2,6,688895,4,2,1000
// A let binds a pair, and its body is a call handed a closure that returns a part of the pair as it
// is. The part is still read after the let has released the pair: first or second element, the pair
// beside a number, and the pair and the part reached through further lets inside the closure. Each
// over 0, 1, 2 and 100,000 calls, and with two results kept and read after 1,000 allocations.
type R =
    | Name(Str)
    | Two(Str, List(Str))

let recursive churn n acc =
    match n with
        | 0 -> acc
        | _ -> churn(n - 1)(Ashes.Text.fromInt(n) :: acc)

let mk =
    given (v) ->
        match v % 2 with
            | 1 -> Name(Ashes.Text.fromInt(v) + "n")
            | _ ->
                []
                |> churn(2)
                |> Two(Ashes.Text.fromInt(v) + "t")

let size a =
    match a with
        | Name(s) -> Ashes.Text.length(s)
        | Two(s, js) -> Ashes.Text.length(s) + Ashes.Collection.List.length(js)

let app f = f(0)

let first n =
    (let pair = (mk(n), mk(n + 1))
    in
        app(given (v) ->
            match pair with
                | (a, _) -> a))

let second n =
    (let pair = (mk(n), mk(n + 1))
    in
        app(given (v) ->
            match pair with
                | (_, b) -> b))

let beside n =
    (let pair = (mk(n), 1)
    in
        app(given (v) ->
            match pair with
                | (a, _) -> a))

let aliased n =
    (let pair = (mk(n), mk(n + 1))
    in
        app(given (v) ->
            let q = pair
            in
                match q with
                    | (a, _) ->
                        let c = a
                        in c))

let recursive total f n acc =
    match n with
        | 0 -> acc
        | _ ->
            total(f)(n - 1)(acc + size(f(n)))

let kept f =
    (let six = f(6)
    in
        let seven = f(7)
        in
            let filler = churn(1000)([])
            in
                Ashes.Text.fromInt(size(six)) + "," + Ashes.Text.fromInt(size(seven)) + "," + Ashes.Text.fromInt(Ashes.Collection.List.length(filler)))

let row f =
    Ashes.Text.fromInt(total(f)(0)(0)) + "," + Ashes.Text.fromInt(total(f)(1)(0)) + "," + Ashes.Text.fromInt(total(f)(2)(0)) + "," + Ashes.Text.fromInt(total(f)(100000)(0)) + "," + kept(f)

Ashes.IO.print(row(first) + ";" + row(second) + ";" + row(beside) + ";" + row(aliased))
