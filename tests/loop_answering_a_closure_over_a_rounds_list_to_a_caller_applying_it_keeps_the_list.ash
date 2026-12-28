// expect: 7 5 8
let recursive churn n acc =
    match n with
        | 0 -> acc
        | _ -> churn(n - 1)(Ashes.Text.fromInt(n) :: acc)

let adder xs i =
    given (x) -> x + i % 7 + Ashes.Collection.List.length(xs)

let recursive bound i n f =
    if i == n
    then f
    else
        let xs = churn(2)([])
        in
            let h = f
            in
                bound(i + 1)(n)(if i % 2 == 0
                then adder(xs)(i)
                else h)

let start =
    adder(churn(1)([]))(1)

Ashes.IO.print(Ashes.Text.fromInt(bound(0)(1000)(adder([])(3))(1)) + " " + Ashes.Text.fromInt(bound(0)(3)(adder([])(3))(1)) + " " + Ashes.Text.fromInt(bound(0)(2001)(start)(1)))
