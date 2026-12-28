// expect: 101,101,101,101,303,1100;206,103,206,106,407,101;312,110,310,110,511,101;50101,101,9714,40101,403,7
// Loops whose closure parameter is replaced by a call's counted closure while the old closure
// lives on: wrapped by the new one on most rounds, wrapped on every second round, handed to a
// call that returns a new closure, a closure over it, or the closure itself, captured by a
// closure literal building a string, moved to a second closure parameter and back, and returned
// by the exit as one of two. The call's slot kept each closure for one more iteration only, so
// a closure that lived longer was held by no one once it died. Each loop runs 0, 1, 2 and
// 100,000 rounds, and the closure the last loop returns is applied after 1,000 further
// allocations.
let recursive churn n acc =
    if n == 0
    then acc
    else churn(n - 1)("c" + Ashes.Text.fromInt(n) :: acc)

let noise (n: Int) =
    []
    |> churn(n)
    |> Ashes.Collection.List.length

let make (tag: Str) =
    (let pairUp x = (x + x, tag)
    in pairUp)

let pick (u: Int) =
    (let l = make("t" + Ashes.Text.fromInt(u % 10))
    in
        let f n =
            given (acc) ->
                match l(n) with
                    | (v, t) ->
                        if Ashes.Text.byteLength(t) == 2
                        then (acc + v) % 1000
                        else acc
        in
            if u % 4 > 1
            then f(u % 7)
            else
                given (acc) -> f(1)(acc) % 500 + 100)

let over (h: Int -> Int) (u: Int) =
    (let l = make("t" + Ashes.Text.fromInt(u % 10))
    in
        let f n =
            given (acc) ->
                match l(n) with
                    | (v, t) ->
                        if Ashes.Text.byteLength(t) + h(1) % 7 > 2
                        then (acc + v) % 1000
                        else acc
        in
            if u % 5 == 0
            then pick(u + 2)
            else
                if u % 3 == 0
                then f(u % 5)
                else
                    if u % 3 == 1
                    then
                        given (acc) -> h(acc) % 1000 + 1
                    else h)

let recursive wraps (i: Int) (h: Int -> Int) (acc: Int) =
    if i <= 0
    then acc + h(1)
    else
        let s = h(1) + noise(3)
        in
            wraps(i - 1)(over(h)(if i % 4 == 0
            then 5
            else 1))((acc + s) % 100000)

let recursive alternates (i: Int) (h: Int -> Int) (acc: Int) =
    if i <= 0
    then acc + h(1)
    else
        if i % 2 == 0
        then
            alternates(i - 1)(over(h)(if i % 8 == 0
            then 5
            else 3))((acc + h(1)) % 100000)
        else alternates(i - 1)(h)((acc + noise(2)) % 100000)

let recursive through (i: Int) (h: Int -> Int) (acc: Int) =
    if i <= 0
    then acc + h(1)
    else
        let s = h(1) + noise(3)
        in
            through(i - 1)(over(h)(i))((acc + s) % 100000)

let recursive captured (i: Int) (h: Int -> Int) (acc: Int) =
    if i <= 0
    then acc + h(1)
    else
        if i % 4 == 0
        then
            captured(i - 1)(pick(i))((acc + h(1)) % 100000)
        else
            captured(i - 1)(given (x) -> Ashes.Text.byteLength(Ashes.Text.fromInt(h(x) % 1000) + "k") + i % 10)((acc + h(1)) % 100000)

let recursive swaps (i: Int) (h: Int -> Int) (g: Int -> Int) (acc: Int) =
    if i <= 0
    then acc + h(1) + 2 * g(1)
    else
        let s = h(1) + noise(3)
        in
            swaps(i - 1)(g)(over(h)(if i % 5 == 0
            then 5
            else 2))((acc + s) % 100000)

let recursive either (i: Int) (h: Int -> Int) (g: Int -> Int) =
    if i <= 0
    then
        if h(1) > g(1)
        then h
        else g
    else
        either(i - 1)(over(h)(i))(h)

let start =
    given (x: Int) -> x + 100

let run (n: Int) =
    (let last = either(n)(start)(start)
    in
        let count = noise(1000)
        in
            Ashes.Text.fromInt(wraps(n)(start)(0)) + "," + Ashes.Text.fromInt(alternates(n)(start)(0)) + "," + Ashes.Text.fromInt(through(n)(start)(0)) + "," + Ashes.Text.fromInt(captured(n)(start)(0)) + "," + Ashes.Text.fromInt(swaps(n)(start)(start)(0)) + "," + Ashes.Text.fromInt(last(count)))

Ashes.IO.print(run(0) + ";" + run(1) + ";" + run(2) + ";" + run(100000))
