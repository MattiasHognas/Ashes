// expect: a;b;kc;d;e;e; 117
let ofList found =
    match found with
        | Some(xs) -> Ashes.Text.join(",")(xs) + ";"
        | None -> "-"

let recursive said show xs acc =
    match xs with
        | [] -> acc
        | v :: rest -> said(show)(rest)(acc + show(Some(v)))

let localOf n =
    (let f s = ofList(Some([s]))
    in f(n))

let handedOf n =
    said(given (x) -> ofList(x))([[n]])("")

let builtOf n =
    said(given (x) -> "k" + ofList(x))([[n]])("")

let recursiveOf n =
    (let recursive f k s =
        if k == 0
        then ofList(Some([s]))
        else f(k - 1)(s)
    in f(2)(n))

let twiceOf n =
    (let f s = ofList(Some([s]))
    in f(n) + ofList(Some([n])))

let all i = localOf("a") + handedOf("b") + builtOf("c") + recursiveOf("d") + twiceOf("e")

let recursive rounds i total =
    if i <= 0
    then total
    else
        rounds(i - 1)(total + Ashes.Text.byteLength(localOf("a")) + Ashes.Text.byteLength(handedOf("b")) + Ashes.Text.byteLength(builtOf("c")) + Ashes.Text.byteLength(recursiveOf("d")) + Ashes.Text.byteLength(twiceOf("e")))

Ashes.IO.print(all(0) + " " + Ashes.Text.fromInt(rounds(9)(0)))
