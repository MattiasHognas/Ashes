// expect: used! 0,4,19,356333/6t:11,10,9,8,7,6,5,4,3,2,1;5n;5;3t:8,7,6,5,4,3,2,1;7,6,5,4,3,2,1;1t:6,5,4,3,2,1;0n/7,6,5,4,3,2,1/0n#1000|0,3,31,383488/6t:11,10,9,8,7,6,5,4,3,2,1;5n;5;3t:8,7,6,5,4,3,2,1;7,6,5,4,3,2,1;1t:6,5,4,3,2,1;0n/3t:8,7,6,5,4,3,2,1/1t:6,5,4,3,2,1#1000|0,4,60,679825/6t:11,10,9,8,7,6,5,4,3,2,1;5n5n;5;3t:8,7,6,5,4,3,2,1;7,6,5,4,3,2,1;1t:6,5,4,3,2,11t:6,5,4,3,2,1;0n/5/7,6,5,4,3,2,1#1000|0,4,19,431783/6t:11,10,9,8,7,6,5,4,3,2,1;6t:11,10,9,8,7,6,5,4,3,2,1;5;3t:8,7,6,5,4,3,2,1;3t:8,7,6,5,4,3,2,1;1t:6,5,4,3,2,1;0n/5n/3t:8,7,6,5,4,3,2,1#1000|0,4,19,356333/6t:11,10,9,8,7,6,5,4,3,2,1;5n;5;3t:8,7,6,5,4,3,2,1;7,6,5,4,3,2,1;1t:6,5,4,3,2,1;0n/6t:11,10,9,8,7,6,5,4,3,2,1/5#1000|0,11,82,1190382/6t:11,10,9,8,7,6,5,4,3,2,16t:11,10,9,8,7,6,5,4,3,2,16t:11,10,9,8,7,6,5,4,3,2,1;5n5n5n;555;3t:8,7,6,5,4,3,2,13t:8,7,6,5,4,3,2,13t:8,7,6,5,4,3,2,1;7,6,5,4,3,2,17,6,5,4,3,2,17,6,5,4,3,2,1;1t:6,5,4,3,2,11t:6,5,4,3,2,11t:6,5,4,3,2,1;0n0n0n/12,11,10,9,8,7,6,5,4,3,2,1/5n#1000
// A tuple beside a parameter of a type with a function field stays in the arena, which releases
// nothing, and the call result stored in it has no complete arena copy: the reference it came with
// was released by nobody, whether or not the tuple was read. The tuple is unread, matched, read
// beside the let bound to its part, nested, returned by a function whose caller reads either part,
// and handed to another function, in loops of zero, one, two and many iterations; the returned
// parts and tuples are read after a thousand further allocations.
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

let first p =
    match p with
        | (a, _) -> a

let unread r n =
    (let p = (viaField(n), r)
    in
        if n % 2 == 0
        then viaCapture(n)
        else r)

let matched r n =
    match (viaField(n), r) with
        | (a, b) ->
            if n % 3 == 0
            then b
            else a

let beside r n =
    (let v = viaField(n)
    in
        let p = (v, r)
        in
            if n % 2 == 0
            then first(p)
            else
                if n % 3 == 0
                then v
                else
                    Name(show(v) + show(first(p))))

let nestedPair r n =
    (let p = (viaField(n), (r, viaCapture(n + 1)))
    in
        match p with
            | (a, (b, c)) ->
                if n % 3 == 0
                then a
                else
                    if n % 3 == 1
                    then b
                    else c)

let build r n = (viaField(n), r)

let fromBuilt r n =
    match build(r)(n) with
        | (a, b) ->
            if n % 2 == 0
            then a
            else b

let keepBoth r n =
    (let p = build(r)(n)
    in
        let junk = burn(3)([])
        in
            match p with
                | (a, b) ->
                    Name(show(a) + show(b) + show(first(p))))

let pickFn k =
    match k with
        | 0 -> unread
        | 1 -> matched
        | 2 -> beside
        | 3 -> nestedPair
        | 4 -> fromBuilt
        | _ -> keepBoth

let recursive count (k: Int) (i: Int) (n: Int) (acc: Int) =
    if i == n
    then acc
    else
        count(k)(i + 1)(n)(acc + Ashes.Text.byteLength(i % 13
        |> pickFn(k)(viaField(i % 5))
        |> show) + Ashes.Text.byteLength(i % 11
        |> pickFn(k)(Name("p"))
        |> show))

let recursive collect (k: Int) (i: Int) (n: Int) acc =
    if i == n
    then acc
    else
        collect(k)(i + 1)(n)(pickFn(k)(viaCapture(i))(i % 13) :: acc)

let later k =
    (let xs = collect(k)(0)(7)([])
    in
        let p =
            build(viaCapture(k))(k + 2)
        in
            let junk = burn(1000)([])
            in
                match p with
                    | (a, b) ->
                        showAll(xs) + "/" + show(a) + "/" + show(b) + "#" + Ashes.Text.fromInt(Ashes.Collection.List.length(junk)))

let row k =
    Ashes.Text.fromInt(count(k)(0)(0)(0)) + "," + Ashes.Text.fromInt(count(k)(0)(1)(0)) + "," + Ashes.Text.fromInt(count(k)(0)(2)(0)) + "," + Ashes.Text.fromInt(count(k)(0)(17000)(0)) + "/" + later(k)

Ashes.IO.print(usedThunk(Unit) + " " + row(0) + "|" + row(1) + "|" + row(2) + "|" + row(3) + "|" + row(4) + "|" + row(5))
