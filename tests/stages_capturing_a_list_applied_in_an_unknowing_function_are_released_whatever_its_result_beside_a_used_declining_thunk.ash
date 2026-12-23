// expect: used! 1101 1201 c100|1101 9 c1 99 1101 2202 330 990 30:c1 none 3303 0 200:c1 600 1492 200:m200 240000 c1 21300
let recursive churn n acc =
    if n == 0
    then acc
    else churn(n - 1)("c" + Ashes.Text.fromInt(n) :: acc)

let num (n: Int) = Ashes.Text.fromInt(n)

let junk = churn(100)([])

let size xs = Ashes.Collection.List.length(xs)

let recursive stage (xs: List(Str)) (extra: Int) =
    match xs with
        | [] -> extra + size(junk) * 10
        | _ :: tail -> stage(tail)(extra + 1)

let recursive three (xs: List(Str)) (a: Int) (b: Int) =
    match xs with
        | [] -> a + b + size(junk) * 10
        | _ :: tail -> three(tail)(a + 1)(b)

let recursive last (xs: List(Str)) (n: Int) =
    match xs with
        | [] -> ("none", n)
        | x :: [] -> (x, n + size(junk) * 10 + 100)
        | _ :: tail -> last(tail)(n)

let recursive rest (xs: List(Str)) (n: Int) =
    match xs with
        | [] -> []
        | _ :: tail ->
            if size(junk) == n
            then tail
            else rest(tail)(n)

let recursive maybe (xs: List(Str)) (n: Int) =
    match xs with
        | [] -> None
        | x :: tail ->
            if size(junk) == n
            then Some(x)
            else maybe(tail)(n)

let useThree g = g(junk)(1)(100)

let use g = g(junk)(1)

let useAll g = g(junk)(100)

let both g h = g(junk)(1) + h(junk)(1)

let through f g = f(g)

let recursive repeat g n acc =
    if n == 0
    then acc
    else repeat(g)(n - 1)(acc + g(junk)(n) - 1100)

let text m =
    match m with
        | None -> "none"
        | Some(s) -> s

let recursive keepTails n acc =
    if n == 0
    then acc
    else keepTails(n - 1)(useAll(rest) :: acc)

let recursive keepTexts n acc =
    if n == 0
    then acc
    else
        keepTexts(n - 1)(text(useAll(maybe)) :: acc)

let recursive keepPairs n acc =
    if n == 0
    then acc
    else keepPairs(n - 1)(use(last) :: acc)

let useFresh g n =
    g(churn(3)(["m" + num(n)]))(100)

let bothFresh g h n =
    g(churn(2)([num(n)]))(100) + h(churn(3)([]))(n)

let recursive keepFreshTails g n acc =
    if n == 0
    then acc
    else keepFreshTails(g)(n - 1)(useFresh(g)(n) :: acc)

let recursive keepFreshTexts n acc =
    if n == 0
    then acc
    else
        keepFreshTexts(n - 1)(text(useFresh(maybe)(n)) :: acc)

let recursive keepFreshPairs n acc =
    if n == 0
    then acc
    else keepFreshPairs(n - 1)(useFresh(last)(n) :: acc)

let recursive sumBoth n acc =
    if n == 0
    then acc
    else sumBoth(n - 1)(acc + bothFresh(stage)(stage)(n) - 2100)

let recursive total lists acc =
    match lists with
        | [] -> acc
        | xs :: tail -> total(tail)(acc + size(xs))

let recursive firsts texts n =
    match texts with
        | [] -> num(n) + ":" + "none"
        | t :: [] -> num(n + 1) + ":" + t
        | _ :: tail -> firsts(tail)(n + 1)

let pairText p =
    match p with
        | (name, n) -> name + "|" + num(n)

let recursive pairTotal pairs acc =
    match pairs with
        | [] -> acc
        | (_, n) :: tail -> pairTotal(tail)(acc + n)

let one = use(stage)

let two = useThree(three)

let pair = use(last)

let tails = keepTails(10)([])

let texts = keepTexts(30)([])

let pairs = keepPairs(3)([])

let freshTails = keepFreshTails(rest)(200)([])

let freshTexts = keepFreshTexts(200)([])

let freshPairs = keepFreshPairs(200)([])

let pairNames =
    Ashes.Collection.List.map(given (p) ->
        match p with
            | (name, _) -> name)(freshPairs)

let again = useFresh(maybe)(1)

let noiseSize =
    []
    |> churn(1000)
    |> size

let restSize =
    rest
    |> useAll
    |> size

let keptNone =
    []
    |> keepTails(0)
    |> size

let deepest =
    Ashes.Collection.List.foldLeft(given (n) ->
        given (t) ->
            n + Ashes.Text.byteLength(Ashes.Text.join("")(t)))(0)(freshTails)

let line1 =
    num(one) + " " + num(two) + " " + pairText(pair) + " " + num(noiseSize / 111) + " " + text(useAll(maybe)) + " " + num(restSize) + " " + num(through(use)(stage)) + " " + num(both(stage)(stage)) + " " + num(repeat(stage)(10)(275)) + " " + num(total(tails)(0)) + " " + firsts(texts)(0) + " " + text(use(maybe)) + " " + num(pairTotal(pairs)(0)) + " " + num(keptNone)

let line2 =
    firsts(freshTexts)(0) + " " + num(total(freshTails)(0)) + " " + num(deepest) + " " + firsts(pairNames)(0) + " " + num(pairTotal(freshPairs)(0)) + " " + text(again) + " " + num(sumBoth(200)(0))

let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

Ashes.IO.print(usedThunk(0) + " " + line1 + " " + line2)
