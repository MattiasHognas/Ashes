// expect: empty a1 a2 b3 1000 used!
// One let-bound successor variant is both successors on one back edge and one of them on two others. Beside a used declining helper.
type Box(a) =
    | Empty
    | Full(a)

let recursive churn n acc =
    if n == 0
    then acc
    else churn(n - 1)("c" + Ashes.Text.fromInt(n) :: acc)

let show b =
    match b with
        | Empty -> "empty"
        | Full(s) -> s

let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let recursive loop n keep last =
    if n == 0
    then
        if n == 0
        then last
        else keep
    else
        let next =
            match last with
                | Empty -> Full("a" + Ashes.Text.fromInt(n))
                | Full(s) ->
                    if n % 3 == 0
                    then Full("b" + Ashes.Text.fromInt(n))
                    else Full(s)
        in
            if n == 1
            then next
            else
                if n % 5 == 0
                then loop(n - 1)(next)(next)
                else
                    if n % 7 == 0
                    then loop(n - 1)(next)(keep)
                    else loop(n - 1)(keep)(next)

let r0 = loop(0)(Empty)(Empty)

let r1 = loop(1)(Full("k" + Ashes.Text.fromInt(1)))(Empty)

let r2 = loop(2)(Full("k" + Ashes.Text.fromInt(2)))(Empty)

let r3 = loop(100000)(Full("k" + Ashes.Text.fromInt(3)))(Empty)

let junk = churn(1000)([])

Ashes.IO.print(show(r0) + " " + show(r1) + " " + show(r2) + " " + show(r3) + " " + Ashes.Text.fromInt(Ashes.Collection.List.length(junk)) + " " + usedThunk(0))
