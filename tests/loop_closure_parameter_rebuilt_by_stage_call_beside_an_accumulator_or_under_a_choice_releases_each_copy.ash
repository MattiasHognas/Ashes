// expect: 11 7 603
// A loop's closure parameter is rebuilt each round by a stage call over a fresh list, once beside an accumulator the old closure is sometimes consed onto and once under a choice against a let naming the old closure, in a program where another loop captures its closure parameter in a closure of an open type: the counted copy made of each stage closure is released when the next replaces it, over 1,000 rounds
let recursive churn n acc =
    match n with
        | 0 -> acc
        | _ -> churn(n - 1)(Ashes.Text.fromInt(n) :: acc)

let adder xs i =
    given (x) -> x + i % 7 + Ashes.Collection.List.length(xs)

let recursive total fs acc =
    match fs with
        | [] -> acc
        | g :: rest -> total(rest)(acc + g(1))

let recursive consed i n f acc =
    if i == n
    then f(1) + total(acc)(0)
    else
        consed(i + 1)(n)(adder(churn(2)([]))(i))(if i % 1000 == 0
        then f :: acc
        else acc)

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

let first =
    adder(churn(1)([]))(1)

let second =
    adder(churn(1)([]))(1)

let over g xs =
    given (x) -> g(x) % 1000 + Ashes.Collection.List.length(xs)

let recursive capturing i n f =
    if i == n
    then f
    else
        []
        |> churn(2)
        |> over(f)
        |> capturing(i + 1)(n)

let third =
    adder(churn(1)([]))(1)

Ashes.IO.print(Ashes.Text.fromInt(consed(0)(1000)(first)([])) + " " + Ashes.Text.fromInt(bound(0)(1000)(second)(1)) + " " + Ashes.Text.fromInt(capturing(0)(800)(third)(1)))
