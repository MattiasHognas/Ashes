// expect: used! |0n|0n|131424|6t:11,10,9,8,7,6,5,4,3,2,1;5n;5;3t:8,7,6,5,4,3,2,1;7,6,5,4,3,2,1;1t:6,5,4,3,2,1;0n#1000|5;5;7,6,5,4,3,2,1;7,6,5,4,3,2,1;0n;0n|6t:11,10,9,8,7,6,5,4,3,2,1;6t:11,10,9,8,7,6,5,4,3,2,1;5;7,6,5,4,3,2,1;0n|6=6t:11,10,9,8,7,6,5,4,3,2,1;4=5;2=7,6,5,4,3,2,1;0=0n|10;5;5;10;10;5;5;10#1000
// A loop asks viaCapture for its result whole (a type with a function field, whose function type
// is not admitted to reference-counted data) and keeps the handed-over cell in an owned slot. An
// arm conses the name bound to it onto the loop's arena accumulator, whose cells own nothing, so
// the slot could not release the cell and the next iteration overwrote it. Before such a self
// call the cell is copied into the arena, the name is rebound to the copy and the slot releases
// the cell: zero, one, two and many iterations, an accumulator the loop also reads, the name
// consed twice, handed to a second parameter and inside a tuple, cells with a function field that
// are never handed over, and lists read after a thousand further allocations. Beside a used
// declining thunk.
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

let recursive loop i n acc =
    if i == n
    then acc
    else
        let x = viaCapture(i % 7)
        in
            if i % 5 == 0
            then loop(i + 1)(n)(x :: acc)
            else loop(i + 1)(n)(acc)

let headWeight xs =
    match xs with
        | [] -> 0
        | h :: _ -> weight(h)

let recursive loopReading i n acc =
    if i == n
    then acc
    else
        let x = viaCapture(i % 7)
        in
            if headWeight(acc) % 2 == 0
            then loopReading(i + 1)(n)(x :: acc)
            else
                if Ashes.Collection.List.length(acc) > 6
                then loopReading(i + 1)(n)(acc)
                else
                    match acc with
                        | [] -> loopReading(i + 1)(n)(acc)
                        | h :: rest -> loopReading(i + 1)(n)(x :: h :: rest)

let recursive loopTwice i n acc =
    if i == n
    then acc
    else
        let x = viaCapture(i % 7)
        in
            if i % 2 == 0
            then loopTwice(i + 1)(n)(x :: x :: acc)
            else loopTwice(i + 1)(n)(acc)

let recursive loopPrev i n acc prev =
    if i == n
    then prev :: acc
    else
        let x = viaCapture(i % 7)
        in
            if i % 2 == 0
            then loopPrev(i + 1)(n)(x :: acc)(x)
            else loopPrev(i + 1)(n)(acc)(prev)

let recursive loopPair i n acc =
    if i == n
    then acc
    else
        let x = viaCapture(i % 7)
        in
            if i % 2 == 0
            then loopPair(i + 1)(n)((i, x) :: acc)
            else loopPair(i + 1)(n)(acc)

let showPair p =
    match p with
        | (i, x) -> Ashes.Text.fromInt(i) + "=" + show(x)

let recursive loopFn i n acc =
    if i == n
    then acc
    else
        let x = viaCapture(4 + i % 2 * 5)
        in
            if i % 3 == 0
            then loopFn(i + 1)(n)(acc)
            else loopFn(i + 1)(n)(x :: acc)

let recursive total xs acc =
    match xs with
        | [] -> acc
        | x :: rest -> total(rest)(acc + weight(x))

let many n =
    total(loop(0)(n)([]))(0)

let afterBurn n =
    (let l = loopReading(0)(n)([])
    in
        let b =
            []
            |> burn(1000)
            |> Ashes.Collection.List.length
        in showAll(l) + "#" + Ashes.Text.fromInt(b))

let l0 = loop(0)(0)([])

let l1 = loop(0)(1)([])

let l2 = loop(0)(2)([])

let pairs = loopPair(0)(7)([])

let burned =
    []
    |> burn(1000)
    |> Ashes.Collection.List.length

Ashes.IO.print(usedThunk(Unit) + " " + showAll(l0) + "|" + showAll(l1) + "|" + showAll(l2) + "|" + Ashes.Text.fromInt(many(100000)) + "|" + afterBurn(30) + "|" + showAll(loopTwice(0)(6)([])) + "|" + showAll(loopPrev(0)(7)([])(Name("p"))) + "|" + Ashes.Text.join(";")(Ashes.Collection.List.map(showPair)(pairs)) + "|" + showAll(loopFn(0)(12)([])) + "#" + Ashes.Text.fromInt(burned))
