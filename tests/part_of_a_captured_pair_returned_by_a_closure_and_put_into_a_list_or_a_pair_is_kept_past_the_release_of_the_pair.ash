// expect: 0,2,6,688895,4,2,1000;0,2,6,688895,4,2,1000
// A closure returns a part of a pair it captured, and its caller puts the call's result into a
// list or into a pair instead of returning it. The part is still read after the pair was released:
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

let inList n =
    (let pair = (mk(n), mk(n + 1))
    in
        [app(given (v) ->
            match pair with
                | (a, _) -> a)])

let inPair n =
    (let pair = (mk(n), mk(n + 1))
    in
        (app(given (v) ->
            match pair with
                | (a, _) -> a), n))

let sizeOfList xs =
    match xs with
        | [] -> 0
        | x :: _ -> size(x)

let sizeOfPair p =
    match p with
        | (x, _) -> size(x)

let recursive total make measure n acc =
    match n with
        | 0 -> acc
        | _ ->
            total(make)(measure)(n - 1)(acc + measure(make(n)))

let kept make measure =
    (let six = make(6)
    in
        let seven = make(7)
        in
            let filler = churn(1000)([])
            in
                Ashes.Text.fromInt(measure(six)) + "," + Ashes.Text.fromInt(measure(seven)) + "," + Ashes.Text.fromInt(Ashes.Collection.List.length(filler)))

let row make measure =
    Ashes.Text.fromInt(total(make)(measure)(0)(0)) + "," + Ashes.Text.fromInt(total(make)(measure)(1)(0)) + "," + Ashes.Text.fromInt(total(make)(measure)(2)(0)) + "," + Ashes.Text.fromInt(total(make)(measure)(100000)(0)) + "," + kept(make)(measure)

Ashes.IO.print(row(inList)(sizeOfList) + ";" + row(inPair)(sizeOfPair))
