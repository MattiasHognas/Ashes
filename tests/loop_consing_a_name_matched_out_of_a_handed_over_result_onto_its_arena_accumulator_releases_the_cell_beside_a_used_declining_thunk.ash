// expect: used! 5;3t:8,7,6,5,4,3,2,1;3t:8,7,6,5,4,3,2,1;7,6,5,4,3,2,1;1t:6,5,4,3,2,1;1t:6,5,4,3,2,1;0n||0n|1t;0n|1t;0n;6t;5n;5;3t;7,6,5,4,3,2,1;7,6,5,4,3,2,1;1t;0n|1t:6,5,4,3,2,1;1t:6,5,4,3,2,1;1t:6,5,4,3,2,1;0n?;0n;6t:11,10,9,8,7,6,5,4,3,2,1;6t:11,10,9,8,7,6,5,4,3,2,1;6t:11,10,9,8,7,6,5,4,3,2,1;5n?;5n;3t:8,7,6,5,4,3,2,1;3t:8,7,6,5,4,3,2,1;3t:8,7,6,5,4,3,2,1;1t:6,5,4,3,2,1;1t:6,5,4,3,2,1;1t:6,5,4,3,2,1;0n?;0n#1000|6,5,4,3,2,1;7;7,6,5,4,3,2,1|400004|1471414
// A loop keeps the cell viaCapture handed over (a type with a function field) in an owned slot
// and conses onto its arena accumulator not only the name the result was bound to but names bound
// from it: an alias, an alias of the alias, a pattern naming the whole value, and the binders of
// a constructor pattern, a cons pattern inside it included. Each of those slots holds the cell or
// a value read out of one of its fields, so before the self call the cell is copied into the
// arena, every such name the arguments mention is rebound to the copy or to the same read of the
// copied field, and the slot releases the cell. Beside a used declining thunk.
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

let recursive loopAlias i n acc =
    if i == n
    then acc
    else
        let x = viaCapture(i % 7)
        in
            let y = x
            in
                if i % 2 == 0
                then loopAlias(i + 1)(n)(y :: acc)
                else loopAlias(i + 1)(n)(x :: y :: acc)

let recursive loopPart i n acc =
    if i == n
    then acc
    else
        let x = viaCapture(i % 7)
        in
            match x with
                | Two(s, js) ->
                    if Ashes.Text.byteLength(s) > 1
                    then loopPart(i + 1)(n)(Name(s) :: acc)
                    else loopPart(i + 1)(n)(Jobs(js) :: x :: acc)
                | Jobs(js) -> loopPart(i + 1)(n)(Jobs(js) :: Jobs(js) :: acc)
                | other -> loopPart(i + 1)(n)(other :: acc)

let recursive loopAliases i n acc =
    if i == n
    then acc
    else
        let x = viaCapture(i % 7)
        in
            let y = x
            in
                let z = y
                in
                    match z with
                        | Name(s) -> loopAliases(i + 1)(n)(Name(s + "?") :: y :: acc)
                        | Two(s, js) -> loopAliases(i + 1)(n)(z :: Two(s)(js) :: x :: acc)
                        | _ -> loopAliases(i + 1)(n)(acc)

let recursive loopNested i n acc =
    if i == n
    then acc
    else
        let x = viaCapture(i % 7)
        in
            match x with
                | Jobs(h :: t) -> loopNested(i + 1)(n)(Jobs(t) :: Name(h) :: x :: acc)
                | _ -> loopNested(i + 1)(n)(acc)

let recursive total xs acc =
    match xs with
        | [] -> acc
        | x :: rest -> total(rest)(acc + weight(x))

let afterBurn n =
    (let l = loopAliases(0)(n)([])
    in
        let b =
            []
            |> burn(1000)
            |> Ashes.Collection.List.length
        in showAll(l) + "#" + Ashes.Text.fromInt(b))

Ashes.IO.print(usedThunk(Unit) + " " + showAll(loopAlias(0)(5)([])) + "|" + showAll(loopPart(0)(0)([])) + "|" + showAll(loopPart(0)(1)([])) + "|" + showAll(loopPart(0)(2)([])) + "|" + showAll(loopPart(0)(9)([])) + "|" + afterBurn(9) + "|" + showAll(loopNested(0)(9)([])) + "|" + Ashes.Text.fromInt(total(loopPart(0)(100000)([]))(0)) + "|" + Ashes.Text.fromInt(total(loopAliases(0)(100000)([]))(0)))
