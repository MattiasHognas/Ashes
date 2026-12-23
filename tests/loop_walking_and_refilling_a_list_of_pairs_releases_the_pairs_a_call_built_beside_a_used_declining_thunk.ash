// expect: used! 7,bzz,4,bz,1,b,2,a, 1w, st,b2,a1,u5,/st,3c,st, yx,x7,yy,xy,y4,xx,yx,x1,yy, 119 148 a1,b2,3c,2000
// Loops walk a list of pairs and refill it: popped and pushed, by a call's list or the rest of
// the list, answered whole, moved to a second list, and with a closure as a part. Such a list
// stayed in the arena, since a tuple was no element the walk-or-refill rule knew, and the pairs
// a call had built were released by nothing.
// Beside a used declining thunk.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let recursive churn n acc =
    match n with
        | 0 -> acc
        | _ -> churn(n - 1)(Ashes.Text.fromInt(n) :: acc)

let recursive joinedPairs xs =
    match xs with
        | [] -> ""
        | (a, b) :: rest -> a + b + "," + joinedPairs(rest)

let recursive joined xs =
    match xs with
        | [] -> ""
        | x :: rest -> x + "," + joined(rest)

let recursive popped i n acc kept =
    if i == n
    then kept
    else
        match acc with
            | (a, b) :: rest ->
                if i % 3 == 0
                then popped(i + 1)(n)(rest)(a :: kept)
                else
                    if i % 3 == 1
                    then popped(i + 1)(n)((b, a) :: (a + "z", Ashes.Text.fromInt(i)) :: rest)(b :: kept)
                    else
                        popped(i + 1)(n)(Ashes.Collection.List.append([(b, b)])(rest))(kept)
            | [] -> popped(i + 1)(n)([("p", Ashes.Text.fromInt(i)), ("q", "r")])(kept)

let recursive whole i acc =
    match acc with
        | [] -> ("none", "none")
        | x :: rest ->
            if i == 0
            then x
            else
                if i % 2 == 0
                then whole(i - 1)(rest)
                else whole(i - 1)((Ashes.Text.fromInt(i), "w") :: x :: rest)

let recursive swapped i n acc other =
    if i == n
    then (acc, other)
    else
        match acc with
            | x :: rest ->
                swapped(i + 1)(n)(if i % 2 == 0
                then rest
                else ("s", "t") :: rest)(x :: other)
            | [] ->
                swapped(i + 1)(n)(Ashes.Collection.List.append(other)([("u", Ashes.Text.fromInt(i))]))([])

let recursive refilled i n acc =
    if i == n
    then acc
    else
        match acc with
            | (a, b) :: rest ->
                refilled(i + 1)(n)((b, a) :: (match i % 3 with
                    | 0 -> rest
                    | 1 -> (a, Ashes.Text.fromInt(i)) :: Ashes.Collection.List.append([(b, b)])(rest)
                    | _ -> acc))
            | [] -> refilled(i + 1)(n)([("x", "y")])

let recursive run i n acc sum =
    if i == n
    then (acc, sum)
    else
        match acc with
            | (f, s) :: rest ->
                run(i + 1)(n)((given (x) -> x + i, Ashes.Text.fromInt(i)) :: (if i % 2 == 0
                then
                    Ashes.Collection.List.append([(given (x) -> x * 2, "d")])(rest)
                else rest))(sum + f(1) + Ashes.Text.byteLength(s))
            | [] ->
                run(i + 1)(n)([(given (x) -> x + 100, "first"), (given (x) -> x + i, "second")])(sum)

let recursive applied xs acc =
    match xs with
        | [] -> acc
        | (f, s) :: rest -> applied(rest)(acc + f(10) + Ashes.Text.byteLength(s))

let base = [("a", Ashes.Text.fromInt(1)), ("b", Ashes.Text.fromInt(2)), (Ashes.Text.fromInt(3), "c")]

let one = popped(0)(11)(base)([])

let two = whole(5)(base)

let three = swapped(0)(9)(base)([])

let four = refilled(0)(8)([])

let five = run(0)(9)([])(0)

let noise = churn(2000)([])

let output =
    joined(one) + " " + joinedPairs([two]) + " " + (match three with
        | (a, b) -> joinedPairs(a) + "/" + joinedPairs(b)) + " " + joinedPairs(four) + " " + (match five with
        | (a, s) ->
            Ashes.Text.fromInt(applied(a)(0)) + " " + Ashes.Text.fromInt(s)) + " " + joinedPairs(base) + Ashes.Text.fromInt(Ashes.Collection.List.length(noise))

Ashes.IO.print(usedThunk(Unit) + " " + output)
