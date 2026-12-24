// expect: 0121,t12,t22,t32,t42,t52,t62 s92s950s950s950s950s950s950s950 ..130..130230..130..130230330..130..130230..130..130230330430 ..130..130230..130..1302303304 2000 0122,t12,t22,t32,t42,t52,t62
let recursive churn (n: Int) (acc: List(Str)) =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else churn(n - 1)(Ashes.Text.fromInt(n) + "-filler" :: acc)

let recursive deep (n: Int) =
    if n == 0
    then
        given (x: Int) -> "0" + Ashes.Text.fromInt(x)
    else
        let prev = deep(n - 1)
        in
            let text = "t" + Ashes.Text.fromInt(n)
            in
                let tail = [text, text + "'"]
                in
                    let c = churn(20)([])
                    in
                        given (x: Int) ->
                            prev(x + c) + "," + text + Ashes.Text.fromInt(Ashes.Collection.List.length(tail))

let recursive pick (n: Int) (s: Str) =
    if n < 2
    then
        given (x: Int) -> s + Ashes.Text.fromInt(x)
    else
        let one = pick(n - 1)(s)
        in
            let two = pick(n - 2)(s)
            in
                let c = churn(50)([])
                in
                    if n % 2 == 0
                    then
                        given (x: Int) -> one(x) + two(c)
                    else one

let recursive two (n: Int) =
    if n == 0
    then
        given (x: Int) -> "."
    else
        let a = two(n - 1)
        in
            let here = a(n) + Ashes.Text.fromInt(n)
            in
                let b = two(n - 1)
                in
                    let c = churn(30)([])
                    in
                        given (x: Int) ->
                            if x > 5
                            then here
                            else b(x) + here + Ashes.Text.fromInt(c)

let d = deep(6)

let p = pick(6)("s" + Ashes.Text.fromInt(9))

let t = two(4)

let c = churn(2000)([])

Ashes.IO.print(d(1) + " " + p(2) + " " + t(1) + " " + t(9) + " " + Ashes.Text.fromInt(c) + " " + d(2))
