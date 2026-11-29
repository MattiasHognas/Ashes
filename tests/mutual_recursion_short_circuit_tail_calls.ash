// expect: even odd
// Mutually recursive members whose cross calls are the right operands of `||` and `&&`.

let recursive isEven (n: Int) = n == 0 || isOdd(n - 1)
and isOdd (n: Int) = n != 0 && isEven(n - 1)

let word (flag: Bool) =
    if flag
    then "even"
    else "odd"

Ashes.IO.print(word(isEven(1000000)) + " " + word(isEven(777777)))
