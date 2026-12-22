// expect: used! 6t:11,10,9,8,7,6,5,4,3,2,16t:11,10,9,8,7,6,5,4,3,2,16t:11,10,9,8,7,6,5,4,3,2,112,11,10,9,8,7,6,5,4,3,2,112-11-10-9-8-7-6-5-4-3-2-18t:13,12,11,10,9,8,7,6,5,4,3,2,16t:11,10,9,8,7,6,5,4,3,2,1|0n555655|0,13,35,6787073|#1000|0n#1000|10;0n;6t:11,10,9,8,7,6,5,4,3,2,1;0n;5n;0n;3t:8,7,6,5,4,3,2,1;0n;0n#1000
// One arm of the join calls a function returning its cell owned, the other takes a value the
// caller does not own as such (a parameter, or a forwarder's result). The join is an argument, a
// let read twice, a match's scrutinee or a tuple's part rather than the function's result, so no
// return settled it and the owned arm's cell was released by nobody. Read in straight code and in
// loop bodies of zero, one, two and many iterations, nested, joined by a match, and consed onto a
// loop's accumulator read after a thousand further allocations.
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

let own n =
    if n % 3 == 0
    then viaField(n)
    else viaCapture(n + 1)

let asArgument r n =
    show(if n % 2 == 0
    then own(n)
    else app(own))

let asLet r n =
    (let x =
        if n % 2 == 0
        then own(n)
        else r
    in show(x) + show(x) + show(r))

let asScrutinee r n =
    match if n % 3 == 0
    then r
    else own(n) with
        | Name(s) -> s
        | Jobs(js) -> Ashes.Text.join("-")(js)
        | Two(s, js) -> s + Ashes.Text.join("-")(js)
        | Fn(f) ->
            2
            |> f
            |> Ashes.Text.fromInt

let nestedMatch r n =
    show(match n % 4 with
        | 0 -> own(n)
        | 1 -> r
        | 2 ->
            if n % 3 == 0
            then own(n + 1)
            else r
        | _ -> app(own))

let returnedLater r n =
    (let x =
        if n % 2 == 0
        then own(n)
        else r
    in
        let junk = burn(2)([])
        in
            if n % 5 == 0
            then r
            else x)

let row r n =
    asArgument(r)(n) + asLet(r)(n) + asScrutinee(r)(n) + nestedMatch(r)(n) + show(returnedLater(r)(n))

let recursive count (i: Int) (n: Int) (acc: Int) =
    if i == n
    then acc
    else
        count(i + 1)(n)(acc + Ashes.Text.byteLength(row(Name("p"))(i % 13)) + Ashes.Text.byteLength(show(if i % 3 == 0
        then own(i % 7)
        else app(own))))

let recursive collect (i: Int) (n: Int) acc =
    if i == n
    then acc
    else
        let x =
            if i % 2 == 0
            then own(i)
            else app(own)
        in collect(i + 1)(n)(x :: acc)

let later n =
    (let xs = collect(0)(n)([])
    in
        let junk = burn(1000)([])
        in
            showAll(xs) + "#" + Ashes.Text.fromInt(Ashes.Collection.List.length(junk)))

Ashes.IO.print(usedThunk(Unit) + " " + row(viaCapture(7))(6) + "|" + row(viaField(4))(9) + "|" + Ashes.Text.fromInt(count(0)(0)(0)) + "," + Ashes.Text.fromInt(count(0)(1)(0)) + "," + Ashes.Text.fromInt(count(0)(2)(0)) + "," + Ashes.Text.fromInt(count(0)(100000)(0)) + "|" + later(0) + "|" + later(1) + "|" + later(9))
