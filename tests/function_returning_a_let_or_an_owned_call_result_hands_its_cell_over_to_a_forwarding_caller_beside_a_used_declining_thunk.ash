// expect: used! 0,12,68,785409/6t:11,10,9,8,7,6,5,4,3,2,1;6t:11,10,9,8,7,6,5,4,3,2,1;5n;3t:8,7,6,5,4,3,2,1;3t:8,7,6,5,4,3,2,1;7,6,5,4,3,2,1;0n#1000|0,12,68,965040/6t:11,10,9,8,7,6,5,4,3,2,1;5n6t:11,10,9,8,7,6,5,4,3,2,1;5n;3t:8,7,6,5,4,3,2,1;7,6,5,4,3,2,13t:8,7,6,5,4,3,2,1;7,6,5,4,3,2,1;0n#1000|0,22,85,581630/lit6;6t:11,10,9,8,7,6,5,4,3,2,1;5;lit3;3t:8,7,6,5,4,3,2,1;1t:6,5,4,3,2,1;lit0#1000
// Every arm of the returned join owns its cell: a call returning it owned, a let bound to such a
// result and returned, or a cell the arm built. app returns its callee's result as it is, so its
// caller asks for the hand-over instead of knowing the callee, and only a join of calls answered:
// with a let among the arms the cell was released by nobody. One let, two lets, a let read on
// another arm, and a built cell, called directly, through app, and picked by a match, in loops of
// zero, one, two and many iterations, and consed onto a loop's accumulator read after a thousand
// further allocations.
// Beside a used declining thunk.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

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

let app f = f(0)

let viaField n =
    (let pair = (mk(n), mk(n + 1))
    in
        app(given (v) ->
            match pair with
                | (a, _) -> a))

let pick r n =
    (let s = mk(n)
    in
        app(given (v) ->
            if n > 100
            then s
            else r))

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

let twoCalls n =
    if n % 2 == 0
    then viaField(n)
    else viaCapture(n)

let letOrCall n =
    (let v = twoCalls(n)
    in
        if n % 3 == 0
        then v
        else twoCalls(n + 1))

let twoLets n =
    (let v = viaCapture(n)
    in
        let w = viaField(n + 1)
        in
            if n % 3 == 0
            then v
            else
                if n % 3 == 1
                then w
                else Name(show(v) + show(w)))

let builtOrCall n =
    match n % 3 with
        | 0 -> Name("lit" + Ashes.Text.fromInt(n))
        | 1 -> viaCapture(n)
        | _ -> letOrCall(n)

let pickFn k =
    match k with
        | 0 -> letOrCall
        | 1 -> twoLets
        | _ -> builtOrCall

let direct k n =
    match k with
        | 0 ->
            n
            |> letOrCall
            |> show
        | 1 ->
            n
            |> twoLets
            |> show
        | _ ->
            n
            |> builtOrCall
            |> show

let forwarded k n =
    match k with
        | 0 ->
            (given (m) -> letOrCall(m + n))
            |> app
            |> show
        | 1 ->
            (given (m) -> twoLets(m + n))
            |> app
            |> show
        | _ ->
            (given (m) -> builtOrCall(m + n))
            |> app
            |> show

let held k n =
    (let x =
        k
        |> pickFn
        |> app
    in
        let y =
            app(given (m) -> twoLets(m + n))
        in show(x) + show(y) + show(x))

let recursive count (k: Int) (i: Int) (n: Int) (acc: Int) =
    if i == n
    then acc
    else
        count(k)(i + 1)(n)(acc + Ashes.Text.byteLength(direct(k)(i % 13) + forwarded(k)(i % 13) + held(k)(i % 7) + show(pickFn(k)(i % 11))))

let recursive collect (k: Int) (i: Int) (n: Int) acc =
    if i == n
    then acc
    else collect(k)(i + 1)(n)(pickFn(k)(i) :: acc)

let later k =
    (let xs = collect(k)(0)(7)([])
    in
        let junk = burn(1000)([])
        in
            showAll(xs) + "#" + Ashes.Text.fromInt(Ashes.Collection.List.length(junk)))

let row k =
    Ashes.Text.fromInt(count(k)(0)(0)(0)) + "," + Ashes.Text.fromInt(count(k)(0)(1)(0)) + "," + Ashes.Text.fromInt(count(k)(0)(2)(0)) + "," + Ashes.Text.fromInt(count(k)(0)(10000)(0)) + "/" + later(k)

Ashes.IO.print(usedThunk(Unit) + " " + row(0) + "|" + row(1) + "|" + row(2))
